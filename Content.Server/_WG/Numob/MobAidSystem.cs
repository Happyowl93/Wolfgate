using Content.Server.Atmos.Rotting;
using Content.Server.Medical.Components;
using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared.Damage;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Medical;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Traits.Assorted;
using Content.Shared.Whitelist;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Finds allies that are down or dead, and treats them with healing items and a defibrillator.</summary>
public sealed partial class MobAidSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ItemToggleSystem _toggle = default!;
    [Dependency] private MobInventorySystem _inventory = default!;
    [Dependency] private MobItemUseSystem _items = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _threshold = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private RottingSystem _rotting = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const int SeenLimit = 16;
    private const int ClaimLimit = 64;
    private const int SeenGapChecks = 3;

    private readonly EntityWhitelist _healing = new() { Components = new[] { "Healing" } };
    private readonly EntityWhitelist _defib = new() { Components = new[] { "Defibrillator" } };
    private readonly Dictionary<EntityUid, (EntityUid Helper, TimeSpan Until)> _claims = new();
    private readonly HashSet<Entity<MobStateComponent>> _found = new();
    private readonly List<EntityUid> _died = new();
    private readonly List<EntityUid> _expired = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MobAidComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _claims.Clear();
        _died.Clear();
    }

    private void OnMobStateChanged(Entity<MobAidComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead && ent.Comp.Revivable)
            _died.Add(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_died.Count == 0)
            return;

        // The mob's own prototype marks it unrevivable in the same death event, so this runs a tick later.
        foreach (var uid in _died)
        {
            if (Exists(uid))
                RemComp<UnrevivableComponent>(uid);
        }

        _died.Clear();
    }

    /// <summary>
    /// Whether the mob has an ally to treat, what treats it and a safe way there. Rate limited. A look reserves the
    /// ally, and keeps the one the mob is already on its way to.
    /// </summary>
    public bool CanAid(EntityUid uid)
    {
        if (!TryComp<MobAidComponent>(uid, out var comp))
            return false;

        var now = _timing.CurTime;
        if (now < comp.NextCheck)
            return comp.Patient != null;

        comp.NextCheck = now + comp.CheckInterval;
        if (comp.Patient is { } patient
            && _claims.TryGetValue(patient, out var claim)
            && claim.Helper == uid
            && TryComp<MobStateComponent>(patient, out var state)
            && NeedsAid((patient, state), comp, out _))
        {
            if (claim.Until < now + comp.SeekClaimTime)
                _claims[patient] = (uid, now + comp.SeekClaimTime);

            return true;
        }

        return TryFindAid(uid, out _, out _);
    }

    /// <summary>
    /// Picks the nearest ally the mob may treat now and the item to use on it, and reserves the ally.
    /// </summary>
    public bool TryFindAid(EntityUid uid, out EntityUid patient, out EntityUid item)
    {
        patient = default;
        item = default;
        if (!TryComp<MobAidComponent>(uid, out var comp))
            return false;

        comp.Patient = null;
        if (!_mobState.IsAlive(uid) || !_senses.IsFighting(uid) || !TryComp<MobItemUseComponent>(uid, out var use))
            return false;

        var now = _timing.CurTime;
        var own = _transform.GetMapCoordinates(uid);
        var calm = _inventory.IsCalm(uid);
        TryComp<MobSensesComponent>(uid, out var senses);
        Prune(comp, now);

        var best = float.MaxValue;
        _found.Clear();
        _lookup.GetEntitiesInRange(own, comp.Range, _found);
        foreach (var other in _found)
        {
            if (other.Owner == uid
                || !NeedsAid(other, comp, out var dead)
                || !HasComp<NumobComponent>(other)
                || !_faction.IsEntityFriendly(uid, other.Owner)
                || comp.GaveUp.TryGetValue(other, out var until) && now < until
                || _claims.TryGetValue(other, out var claim)
                    && claim.Helper != uid
                    && now < claim.Until
                    && _mobState.IsAlive(claim.Helper))
                continue;

            if (!comp.Medic)
            {
                // An ally not seen down for a few looks was up in between, so its wait starts over.
                if (!comp.Seen.TryGetValue(other, out var seen) || now - seen.Last > comp.CheckInterval * SeenGapChecks)
                    seen.First = now;

                comp.Seen[other] = (seen.First, now);
                if (now - seen.First < comp.DeferTime)
                    continue;
            }

            var position = _transform.GetMapCoordinates(other);
            var distance = (position.Position - own.Position).Length();
            if (distance >= best)
                continue;

            // In a fight the ally and the way to it must be out of every known hostile's sight.
            if (!calm
                && (senses == null
                    || Seen(senses, position)
                    || Seen(senses, new MapCoordinates((position.Position + own.Position) / 2f, own.MapId))))
                continue;

            if (!TryPickItem((uid, use), other, dead, comp, calm, out var found))
                continue;

            best = distance;
            patient = other;
            item = found;
        }

        if (best == float.MaxValue)
            return false;

        // A short hold while the mob is on its way. The full one starts when it begins to treat.
        comp.Patient = patient;
        _claims[patient] = (uid, now + comp.SeekClaimTime);
        return true;
    }

    /// <summary>
    /// Drops what has run out: allies the mob gave up on, first sights and, past a limit, reservations.
    /// </summary>
    private void Prune(MobAidComponent comp, TimeSpan now)
    {
        if (comp.Seen.Count > SeenLimit)
            comp.Seen.Clear();

        _expired.Clear();
        foreach (var (ally, until) in comp.GaveUp)
        {
            if (now >= until)
                _expired.Add(ally);
        }

        foreach (var ally in _expired)
        {
            comp.GaveUp.Remove(ally);
        }

        if (_claims.Count <= ClaimLimit)
            return;

        _expired.Clear();
        foreach (var (ally, claim) in _claims)
        {
            if (now >= claim.Until)
                _expired.Add(ally);
        }

        foreach (var ally in _expired)
        {
            _claims.Remove(ally);
        }
    }

    /// <summary>Whether the ally is down or dead, and if dead whether it can still be brought back.</summary>
    private bool NeedsAid(Entity<MobStateComponent> ent, MobAidComponent comp, out bool dead)
    {
        dead = ent.Comp.CurrentState == MobState.Dead;
        if (dead)
            return comp.Revive && !HasComp<UnrevivableComponent>(ent) && !_rotting.IsRotten(ent);

        return ent.Comp.CurrentState == MobState.Critical
            || TryComp<WolfmedConsciousnessComponent>(ent, out var consciousness)
                && consciousness.State != WolfmedConsciousness.Up;
    }

    private bool Seen(MobSensesComponent senses, MapCoordinates position)
    {
        foreach (var entry in senses.Known)
        {
            if (_senses.CanSee(_ai.ToMap(entry.Position), position))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Whether the body's damage is under its death threshold by the margin, so a defibrillator works.
    /// </summary>
    private bool CanShock(EntityUid patient, float margin)
    {
        return TryComp<DamageableComponent>(patient, out var damageable)
            && _threshold.TryGetThresholdForState(patient, MobState.Dead, out var threshold)
            && _threshold.CheckVitalDamage(patient, damageable) < threshold.Value - margin;
    }

    /// <summary>
    /// The defibrillator for a dead ally whose damage allows it, else a healing item that treats the ally. A dead
    /// ally is only healed when a defibrillator is there for afterwards. Items are fetched only out of a fight.
    /// </summary>
    private bool TryPickItem(Entity<MobItemUseComponent> ent, EntityUid patient, bool dead, MobAidComponent comp,
        bool calm, out EntityUid item)
    {
        item = default;
        if (dead)
        {
            if (!_items.TryFindItem(ent, _defib, calm, out var defib))
                return false;

            if (CanShock(patient, 0f))
            {
                item = defib;
                return true;
            }
        }

        // The answer depends on the ally, so a failed search must not start the wait that blocks the next ally's.
        return _items.TryFindItem(ent, new MobItemQuery(_healing,
            calm ? MobItemSources.All : MobItemSources.Carried, Patient: patient), out item, false);
    }

    /// <summary>Whether the item still does something for the ally.</summary>
    public bool StillNeeds(EntityUid uid, EntityUid patient, EntityUid item)
    {
        if (!Exists(item)
            || !TryComp<MobAidComponent>(uid, out var comp)
            || !TryComp<MobStateComponent>(patient, out var state)
            || !NeedsAid((patient, state), comp, out var dead))
            return false;

        if (HasComp<DefibrillatorComponent>(item))
            return dead && CanShock(patient, 0f);

        return TryComp<HealingComponent>(item, out var healing)
            && _items.Treats(healing, patient)
            && !(dead && CanShock(patient, comp.ReviveMargin));
    }

    /// <summary>
    /// Uses the held item on the ally the way a player does: a defibrillator is switched on in the hand first, then
    /// the item is clicked on the ally. False once the mob has tried too often.
    /// </summary>
    public bool Treat(EntityUid uid, EntityUid patient, EntityUid item)
    {
        if (!TryComp<MobAidComponent>(uid, out var comp))
            return false;

        var now = _timing.CurTime;
        if (now < comp.NextTry)
            return true;

        comp.NextTry = now + comp.RetryDelay;
        if (!CountTry(comp, patient, now) || !_hands.IsHolding(uid, item, out var hand))
            return false;

        _hands.TrySetActiveHand(uid, hand.Name);
        if (HasComp<DefibrillatorComponent>(item) && !_toggle.IsActivated(item))
        {
            _interaction.UseInHandInteraction(uid, item, checkUseDelay: false);
            return true;
        }

        _interaction.InteractUsing(uid, item, patient, Transform(patient).Coordinates);
        return true;
    }

    /// <summary>Counts a visit that found the ally out of reach, so the mob gives up on one it can't get to.</summary>
    public void Miss(EntityUid uid, EntityUid patient)
    {
        if (TryComp<MobAidComponent>(uid, out var comp))
            CountTry(comp, patient, _timing.CurTime);
    }

    /// <summary>
    /// Counts a try on the ally. False once there were too many, and the mob then leaves it for a while.
    /// </summary>
    private bool CountTry(MobAidComponent comp, EntityUid patient, TimeSpan now)
    {
        if (comp.Treating != patient || now - comp.LastTry > comp.GiveUpTime)
        {
            comp.Treating = patient;
            comp.Tries = 0;
        }

        comp.LastTry = now;
        if (++comp.Tries <= comp.MaxTries)
            return true;

        comp.Tries = 0;
        comp.Patient = null;
        comp.GaveUp[patient] = now + comp.GiveUpTime;
        return false;
    }

    /// <summary>
    /// Counts a start towards an ally. After too many in a row that never reach it, such as with no route, the mob
    /// gives up on that ally for a while.
    /// </summary>
    public void NoteSeek(EntityUid uid, EntityUid patient)
    {
        if (!TryComp<MobAidComponent>(uid, out var comp))
            return;

        if (comp.Seeking != patient)
        {
            comp.Seeking = patient;
            comp.SeekCount = 0;
        }

        if (++comp.SeekCount <= comp.SeekTries)
            return;

        comp.Seeking = null;
        comp.Patient = null;
        comp.GaveUp[patient] = _timing.CurTime + comp.GiveUpTime;
    }

    /// <summary>Starts treating an ally in reach and reserves it for the mob.</summary>
    public void Begin(EntityUid uid, EntityUid patient)
    {
        if (!TryComp<MobAidComponent>(uid, out var comp))
            return;

        comp.Seeking = null;
        comp.NextTry = TimeSpan.Zero;
        _claims[patient] = (uid, _timing.CurTime + comp.ClaimTime);
    }

    /// <summary>
    /// Ends a visit: frees the ally for others, puts the item away and readies the gun. Safe to call again, and for
    /// a visit that never reached the ally.
    /// </summary>
    public void End(EntityUid uid, EntityUid patient, EntityUid item)
    {
        if (_claims.TryGetValue(patient, out var claim) && claim.Helper == uid)
            _claims.Remove(patient);

        if (TryComp<MobAidComponent>(uid, out var comp))
        {
            comp.Patient = null;
            comp.NextCheck = TimeSpan.Zero;
        }

        if (Exists(item) && _hands.IsHolding(uid, item, out _))
            _inventory.StowHeld(uid, item);

        _inventory.TakeGunBack(uid);
        if (_inventory.TryGetHeldGun(uid, out var gun))
            _inventory.Ready(uid, gun);
    }
}

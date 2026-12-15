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
    [Dependency] private MobCommsSystem _comms = default!;
    [Dependency] private MobInventorySystem _inventory = default!;
    [Dependency] private MobItemUseSystem _items = default!;
    [Dependency] private MobMercySystem _mercy = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _threshold = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private RottingSystem _rotting = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const int SeenLimit = 16;
    private const int ClaimLimit = 64;
    private const int SeenGapChecks = 3;

    private readonly EntityWhitelist _healing = new() { Components = new[] { "Healing" } };
    private readonly EntityWhitelist _defib = new() { Components = new[] { "Defibrillator" } };
    private readonly EntityWhitelist _hypo = new() { Components = new[] { "Hypospray" } };
    private readonly Dictionary<EntityUid, (EntityUid Helper, TimeSpan Until)> _claims = new();

    private const int MaxNoCall = 256;

    /// <summary>The allies a medic was asked for before anyone fetched, and when.</summary>
    private readonly Dictionary<EntityUid, TimeSpan> _medicAsked = new();

    /// <summary>Allies already called for, or found past help, and until when no one calls for them.</summary>
    private readonly Dictionary<EntityUid, TimeSpan> _noCall = new();
    private readonly HashSet<Entity<MobStateComponent>> _found = new();
    private readonly HashSet<Entity<MobStateComponent>> _fallen = new();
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
        _noCall.Clear();
        _medicAsked.Clear();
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
            && NeedsAid((patient, state), comp, out _)
            // A foe is only treated while the mob stays calm.
            && (_faction.IsEntityFriendly(uid, patient) || _mercy.IsPatient(uid, patient)))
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

        var kept = comp.Patient ?? comp.Seeking;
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
        // The ally the mob is already helping stays its ally on a trip out of range to fetch an item.
        if (kept is { } helped && TryComp<MobStateComponent>(helped, out var keptState))
            _found.Add((helped, keptState));

        // So does an ally another mob called it to.
        _expired.Clear();
        foreach (var (called, until) in comp.Called)
        {
            if (now >= until || !TryComp<MobStateComponent>(called, out var calledState))
                _expired.Add(called);
            else
                _found.Add((called, calledState));
        }

        foreach (var called in _expired)
        {
            comp.Called.Remove(called);
        }

        EntityUid? unhelped = null;
        var bestAlly = false;

        foreach (var other in _found)
        {
            if (other.Owner == uid || !NeedsAid(other, comp, out var dead))
                continue;

            // A merciful mob treats a downed foe too, once every ally is seen to.
            var ally = HasComp<NumobComponent>(other) && _faction.IsEntityFriendly(uid, other.Owner);
            if (!ally && (bestAlly || !_mercy.IsPatient(uid, other))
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
            if (distance >= best && !(ally && !bestAlly))
                continue;

            // An ally lying past the leash and its search stray is left where it is.
            if (!_ai.IsInsideLeash(uid, Transform(other).GridUid, position, true))
                continue;

            // In a fight the ally and the way to it must be out of every known hostile's sight.
            if (!calm
                && (senses == null
                    || Seen(senses, position)
                    || Seen(senses, new MapCoordinates((position.Position + own.Position) / 2f, own.MapId))))
                continue;

            if (!TryPickItem((uid, use), other, dead, comp, calm, out var found, out var hopeless))
            {
                // A medic is the one who gets called, and a body nothing can bring back is called for by no one.
                if (hopeless)
                    _noCall[other] = now + comp.CallTime;
                else if (ally
                    && !comp.Medic
                    && !comp.Called.ContainsKey(other)
                    && !(_noCall.TryGetValue(other, out var quiet) && now < quiet))
                    unhelped ??= other;

                continue;
            }

            best = distance;
            bestAlly = ally;
            patient = other;
            item = found;
        }

        if (best == float.MaxValue)
        {
            // Nothing to treat the ally with: someone who has is called over the comms.
            if (unhelped is { } left && comp.CallsForAid && now >= comp.NextCall)
            {
                comp.NextCall = now + comp.CallCooldown;
                if (_noCall.Count >= MaxNoCall)
                    _noCall.Clear();

                _noCall[left] = now + comp.CallTime;
                _medicAsked[left] = now;
                _comms.CallAid(uid, left, now);
            }

            return false;
        }

        // A short hold while the mob is on its way. The full one starts when it begins to treat.
        comp.Patient = patient;
        _claims[patient] = (uid, now + comp.SeekClaimTime);
        return true;
    }

    /// <summary>Whether the mob has an item to throw to a hurt ally it can't safely walk to. Rate limited.</summary>
    public bool CanThrowAid(EntityUid uid)
    {
        if (!TryComp<MobAidComponent>(uid, out var comp) || !comp.Throws)
            return false;

        var now = _timing.CurTime;
        if (now < comp.NextThrow)
            return false;

        if (now < comp.NextThrowCheck)
            return comp.ThrowReady;

        comp.NextThrowCheck = now + comp.CheckInterval;
        comp.ThrowReady = TryFindThrow(uid, out _, out _);
        return comp.ThrowReady;
    }

    /// <summary>
    /// Picks the nearest hurt ally that is up, has no healing item on it or in reach, stands in a hostile's sight
    /// and has a clear line from the mob, and a carried item that treats it. Reserves the ally.
    /// </summary>
    public bool TryFindThrow(EntityUid uid, out EntityUid ally, out EntityUid item)
    {
        ally = default;
        item = default;
        if (!TryComp<MobAidComponent>(uid, out var comp)
            || !comp.Throws
            || !_mobState.IsAlive(uid)
            || !TryComp<MobItemUseComponent>(uid, out var use)
            || !TryComp<MobSensesComponent>(uid, out var senses)
            || senses.Known.Count == 0
            || _ai.Hurt(uid) > comp.ThrowOwnHurt)
            return false;

        var now = _timing.CurTime;
        var own = _transform.GetMapCoordinates(uid);
        var best = float.MaxValue;
        _found.Clear();
        _lookup.GetEntitiesInRange(own, comp.ThrowRange, _found);
        foreach (var other in _found)
        {
            if (other.Owner == uid
                || other.Comp.CurrentState != MobState.Alive
                || NeedsAid(other, comp, out _)
                || !HasComp<NumobComponent>(other)
                || !TryComp<MobItemUseComponent>(other, out var theirs)
                || !_faction.IsEntityFriendly(uid, other.Owner)
                || _ai.Hurt(other) < comp.ThrowHurt
                || _claims.TryGetValue(other, out var claim)
                    && claim.Helper != uid
                    && now < claim.Until
                    && _mobState.IsAlive(claim.Helper))
                continue;

            var position = _transform.GetMapCoordinates(other);
            var distance = (position.Position - own.Position).Length();
            if (distance >= best
                || !_senses.CanSee(own, position)
                || !Seen(senses, position)
                    && !Seen(senses, new MapCoordinates((position.Position + own.Position) / 2f, own.MapId)))
                continue;

            // An item at the ally's feet counts, or the mob would throw its whole kit.
            if (_items.TryFindItem((other.Owner, theirs), new MobItemQuery(_healing, Patient: other), out _, false)
                || _items.TryFindItem((other.Owner, theirs), new MobItemQuery(_hypo, Patient: other), out _, false)
                || !_items.TryFindItem((uid, use), new MobItemQuery(_hypo, MobItemSources.Carried, Patient: other),
                    out var found, false)
                && !_items.TryFindItem((uid, use), new MobItemQuery(_healing, MobItemSources.Carried, Patient: other),
                    out found, false))
                continue;

            best = distance;
            ally = other;
            item = found;
        }

        if (best == float.MaxValue)
            return false;

        _claims[ally] = (uid, now + comp.SeekClaimTime);
        return true;
    }

    /// <summary>Starts the wait before the next throw and frees the ally.</summary>
    public void Thrown(EntityUid uid, EntityUid ally)
    {
        if (_claims.TryGetValue(ally, out var claim) && claim.Helper == uid)
            _claims.Remove(ally);

        if (!TryComp<MobAidComponent>(uid, out var comp))
            return;

        comp.NextThrow = _timing.CurTime + comp.ThrowCooldown;
        comp.ThrowReady = false;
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
    /// Whether healing every kind of damage the item treats would leave the body under its death threshold by the
    /// margin. False for a body dead of damage the item does nothing for.
    /// </summary>
    private bool CanBringBack(EntityUid patient, EntityUid item, float margin)
    {
        if (!TryComp<HealingComponent>(item, out var healing)
            || !TryComp<DamageableComponent>(patient, out var damageable)
            || !_threshold.TryGetThresholdForState(patient, MobState.Dead, out var threshold))
            return true;

        var healable = 0f;
        foreach (var (type, amount) in healing.Damage.DamageDict)
        {
            if (amount < 0 && damageable.Damage.DamageDict.TryGetValue(type, out var has) && has > 0)
                healable += has.Float();
        }

        return _threshold.CheckVitalDamage(patient, damageable).Float() - healable < threshold.Value.Float() - margin;
    }

    /// <summary>
    /// Whether the mob, with nothing on it for the ally, called a medic that can hear it and still waits for it
    /// before going to fetch an item itself.
    /// </summary>
    private bool WaitsForMedic(EntityUid uid, EntityUid patient, MobAidComponent comp)
    {
        // Nobody is called over the comms for a foe.
        if (comp.Medic
            || !comp.CallsForAid
            || comp.MedicWait <= TimeSpan.Zero
            || !_faction.IsEntityFriendly(uid, patient))
            return false;

        // One ask per ally for everyone, or every mob on the comms would call for the same one.
        var now = _timing.CurTime;
        if (!_medicAsked.TryGetValue(patient, out var asked) || now - asked >= comp.CallTime)
        {
            if (now < comp.NextCall || !_comms.MedicHears(uid))
                return false;

            comp.NextCall = now + comp.CallCooldown;
            if (_medicAsked.Count >= MaxNoCall)
                _medicAsked.Clear();

            asked = now;
            _medicAsked[patient] = now;
            _noCall[patient] = now + comp.CallTime;
            _comms.CallAid(uid, patient, now);
        }

        return now - asked < comp.MedicWait;
    }

    /// <summary>
    /// Whether the item is neither on the mob nor within its own search range, so getting it is a trip.
    /// </summary>
    private bool IsFar(Entity<MobItemUseComponent> ent, EntityUid item)
    {
        var own = _transform.GetMapCoordinates(ent);
        var there = _transform.GetMapCoordinates(item);
        return there.MapId != own.MapId || (there.Position - own.Position).Length() > ent.Comp.SearchRange;
    }

    /// <summary>
    /// The defibrillator for a dead ally whose damage allows it, else a healing item that treats the ally. A dead
    /// ally is only healed when a defibrillator is there for afterwards. Items are fetched only out of a fight.
    /// </summary>
    private bool TryPickItem(Entity<MobItemUseComponent> ent, EntityUid patient, bool dead, MobAidComponent comp,
        bool calm, out EntityUid item, out bool hopeless)
    {
        item = default;
        hopeless = false;
        if (dead)
        {
            if (!_items.TryFindItem(ent, _defib, calm, out var defib)
                && !(calm && !WaitsForMedic(ent, patient, comp) && TryFetch(ent, comp, true, out defib)))
                return false;

            if (IsFar(ent, defib) && WaitsForMedic(ent, patient, comp))
                return false;

            if (CanShock(patient, comp.ReviveMargin))
            {
                item = defib;
                return true;
            }
        }

        // The answer depends on the ally, so a failed search must not start the wait that blocks the next ally's.
        var sources = calm ? MobItemSources.All : MobItemSources.Carried;
        // A bleeding ally first gets what stops the bleeding, when the mob has it at hand.
        if (!dead
            && _items.IsBleeding(patient)
            && _items.TryFindItem(ent, new MobItemQuery(_healing, sources, Patient: patient, BleedOnly: true), out item,
                false)
            && !IsFar(ent, item))
            return true;

        if (!_items.TryFindItem(ent, new MobItemQuery(_healing, sources, Patient: patient), out item, false)
            && !(calm && !WaitsForMedic(ent, patient, comp) && TryFetch(ent, comp, false, out item)))
            return false;

        if (IsFar(ent, item) && WaitsForMedic(ent, patient, comp))
            return false;

        // A dead ally is only healed when that can bring it under the threshold a defibrillator needs.
        hopeless = dead && !CanBringBack(patient, item, comp.ReviveMargin);
        return !hopeless;
    }

    /// <summary>
    /// Looks far for a defibrillator or a healing item: loose or in a supply point within
    /// <see cref="MobAidComponent.FetchRange"/>, then in a fallen ally's kit. Between two looks the last find is kept
    /// while it can still be taken.
    /// </summary>
    private bool TryFetch(Entity<MobItemUseComponent> ent, MobAidComponent comp, bool defib, out EntityUid item)
    {
        item = default;
        if (!comp.Fetches)
            return false;

        var whitelist = defib ? _defib : _healing;
        var now = _timing.CurTime;
        if (now < comp.NextFetch)
        {
            if ((defib ? comp.FetchedDefib : comp.FetchedHealing) is not { } last || !_items.IsFree(ent, last))
                return false;

            item = last;
            return true;
        }

        comp.NextFetch = now + comp.FetchInterval;
        var found = _items.TryFindLoose(ent, new MobItemQuery(whitelist, Range: comp.FetchRange), out item);
        if (!found && comp.TakesFromFallen)
        {
            _fallen.Clear();
            // With no home area and no grid, as in open space, the look falls back to the mob's own search range.
            MapCoordinates centre = default;
            var reach = 0f;
            var home = comp.FetchRange <= 0f && _ai.TryGetHomeReach(ent, out centre, out reach);
            if (home)
                _lookup.GetEntitiesInRange(centre, reach, _fallen);
            else
            {
                _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(ent),
                    comp.FetchRange > 0f ? comp.FetchRange : ent.Comp.SearchRange, _fallen);
            }

            foreach (var other in _fallen)
            {
                if (other.Owner == ent.Owner
                    || home
                    && !_ai.IsInHome(ent, Transform(other).GridUid, _transform.GetMapCoordinates(other))
                    || _senses.IsFighting(other, false)
                    || !HasComp<NumobComponent>(other)
                    || !_faction.IsEntityFriendly(ent.Owner, other.Owner)
                    || !_items.TryFindOn(ent, whitelist, other, out item))
                    continue;

                found = true;
                break;
            }
        }

        if (defib)
            comp.FetchedDefib = found ? item : null;
        else
            comp.FetchedHealing = found ? item : null;

        return found;
    }

    /// <summary>Whether the item still does something for the ally.</summary>
    public bool StillNeeds(EntityUid uid, EntityUid patient, EntityUid item)
    {
        if (!Exists(item)
            || !TryComp<MobAidComponent>(uid, out var comp)
            || !TryComp<MobStateComponent>(patient, out var state)
            || !NeedsAid((patient, state), comp, out var dead)
            // A foe is treated only while the mob stays calm, so a fight that starts ends the treatment.
            || !_faction.IsEntityFriendly(uid, patient) && !_mercy.IsPatient(uid, patient))
            return false;

        if (HasComp<DefibrillatorComponent>(item))
            return dead && CanShock(patient, comp.ReviveMargin);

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
            comp.LastSeek = TimeSpan.Zero;
        }

        var now = _timing.CurTime;
        if (comp.SeekCount > 0 && now - comp.LastSeek < comp.SeekGap)
            return;

        comp.LastSeek = now;
        if (++comp.SeekCount <= comp.SeekTries)
            return;

        comp.Seeking = null;
        comp.Patient = null;
        comp.GaveUp[patient] = now + comp.GiveUpTime;
    }

    /// <summary>
    /// Lets go of a patient that is a foe, for a mob that is no longer calm. True when there was one, so the walk
    /// to it can be ended.
    /// </summary>
    public bool DropFoe(EntityUid uid)
    {
        if (!TryComp<MobAidComponent>(uid, out var comp)
            || comp.Patient is not { } patient
            || _faction.IsEntityFriendly(uid, patient))
            return false;

        comp.Patient = null;
        comp.Seeking = null;
        return true;
    }

    /// <summary>Starts treating an ally in reach and reserves it for the mob.</summary>
    public void Begin(EntityUid uid, EntityUid patient)
    {
        if (!TryComp<MobAidComponent>(uid, out var comp))
            return;

        comp.Seeking = null;
        comp.NextTry = TimeSpan.Zero;
        _claims[patient] = (uid, _timing.CurTime + comp.ClaimTime);
        _mercy.Give(uid, patient);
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

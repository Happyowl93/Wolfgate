using Content.Server.Chat.Systems;
using Content.Shared._WG.Numob;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Works out each mob's morale and the state it leads to: steady, cover, regroup or flee.</summary>
public sealed partial class MobMoraleSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private MobInventorySystem _inventory = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobSquadSystem _squad = default!;
    [Dependency] private MobHiveSystem _hive = default!;
    [Dependency] private MobCoverSystem _cover = default!;
    [Dependency] private MobOrderSystem _order = default!;
    [Dependency] private MobPullBackSystem _pullBack = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan LeaderInterval = TimeSpan.FromSeconds(1);

    private const string SurrenderEmote = "WGNumobSurrender";

    private readonly HashSet<Entity<MobMoraleComponent>> _nearby = new();
    private float _deathRange;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobMoraleComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<MobMoraleComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<MobMoraleComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<MobMoraleComponent, MobNearMissEvent>(OnNearMiss);
        SubscribeLocalEvent<MobStateChangedEvent>(OnMobStateChanged);
    }

    private void OnStartup(Entity<MobMoraleComponent> ent, ref ComponentStartup args)
    {
        _deathRange = MathF.Max(_deathRange, ent.Comp.AllyDeathRange);
    }

    private void OnShutdown(Entity<MobMoraleComponent> ent, ref ComponentShutdown args)
    {
        RemComp<MobMoraleSignalComponent>(ent);
    }

    private void OnDamageChanged(Entity<MobMoraleComponent> ent, ref DamageChangedEvent args)
    {
        if (!_ai.Enabled || !args.DamageIncreased || args.Origin is not { } origin || _ai.Attacker(origin) == ent.Owner)
            return;

        AddSuppression(ent.Comp, ent.Comp.DamageGain);
        _pullBack.NoteHit(ent);
        if (ent.Comp.State >= MobMoraleState.Flee && !ent.Comp.LastStand)
            CountLastStandHit(ent);
    }

    /// <summary>Counts a hit on a fleeing or surrendered mob, and starts its last stand once enough land.</summary>
    private void CountLastStandHit(Entity<MobMoraleComponent> ent)
    {
        var now = _timing.CurTime;
        if (ent.Comp.FleeHits == 0 || now - ent.Comp.FleeHitsAt > ent.Comp.LastStandWindow)
        {
            ent.Comp.FleeHits = 0;
            ent.Comp.FleeHitsAt = now;
        }

        ent.Comp.FleeHits++;
        if (ent.Comp.FleeHits < ent.Comp.LastStandHits)
            return;

        ent.Comp.LastStand = true;
        ent.Comp.Suppression = 0f;
        ent.Comp.State = MobMoraleState.Steady;
        ent.Comp.StateSince = now;
        RemComp<MobMoraleSignalComponent>(ent);
        _bark.TryBark(ent, MobBarkKind.LastStand);
        _ai.Record(ent, MobDecisionKind.Morale, null, (float) MobMoraleState.Steady);
    }

    private void OnNearMiss(Entity<MobMoraleComponent> ent, ref MobNearMissEvent args)
    {
        AddSuppression(ent.Comp, ent.Comp.NearMissGain);
    }

    /// <summary>Hits the morale of allies that see a mob go down, or rallies them for an enraging leader.</summary>
    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            RemComp<MobMoraleSignalComponent>(args.Target);

        if (!_ai.Running || args.OldMobState != MobState.Alive)
            return;

        var now = _timing.CurTime;
        var fallen = _transform.GetMapCoordinates(args.Target);
        if (HasComp<NumobComponent>(args.Target))
            _cover.RecordDeath(args.Target);

        TryComp<MobLeaderComponent>(args.Target, out var leader);
        var left = 0;
        EntityUid? witness = null;
        EntityUid? rallier = null;
        _nearby.Clear();
        _lookup.GetEntitiesInRange(fallen, MathF.Max(_deathRange, leader?.Range ?? 0f), _nearby);
        foreach (var (uid, morale) in _nearby)
        {
            if (uid == args.Target)
                continue;

            var xform = Transform(uid);
            var position = _transform.GetWorldPosition(xform);
            if ((position - fallen.Position).Length() > MathF.Max(morale.AllyDeathRange, leader?.Range ?? 0f))
                continue;

            if (!_mobState.IsAlive(uid) || !_faction.IsEntityFriendly(uid, args.Target))
                continue;

            left++;
            if (!_senses.CanSee(new(position, xform.MapID), fallen))
                continue;

            var residual = GetDeathPenalty(morale, now);
            morale.NextLeaderCheck = now;
            morale.DeathPenaltyAt = now;
            witness ??= uid;
            if (leader is { Enrage: true })
            {
                morale.Suppression = 0f;
                morale.DeathPenalty = -leader.DeathPenalty;
                morale.RallyUntil = now + morale.RallyTime;
                continue;
            }

            AddSuppression(morale, morale.AllyDeathGain);
            morale.DeathPenalty = residual + (leader?.DeathPenalty ?? morale.AllyDeathPenalty);
            if (rallier == null && HasComp<MobLeaderComponent>(uid))
                rallier = uid;
        }

        _nearby.Clear();
        if (witness != null && leader != null)
            _bark.TryBark(witness.Value, MobBarkKind.LeaderDown, left);
        else if (rallier != null)
            _bark.TryBark(rallier.Value, MobBarkKind.Rally, left);
        else if (witness != null)
        {
            left = SquadLeft(witness.Value, args.Target) ?? left;
            _bark.TryBark(witness.Value, left == 1 ? MobBarkKind.LastStanding : MobBarkKind.ManDown, left);
        }
    }

    /// <summary>How many living members the mob's squad has besides the fallen one, or null without a squad.</summary>
    private int? SquadLeft(EntityUid uid, EntityUid fallen)
    {
        if (!_squad.TryGetGroup(uid, out var group))
            return null;

        var count = 0;
        foreach (var member in group.Members)
        {
            if (member != fallen && _mobState.IsAlive(member))
                count++;
        }

        return count;
    }

    private void AddSuppression(MobMoraleComponent morale, float amount)
    {
        var now = _timing.CurTime;
        morale.Suppression = MathF.Min(1f, GetSuppression(morale, now) + amount);
        morale.SuppressionAt = now;
    }

    /// <summary>Suppression after it has decayed since its hold ended.</summary>
    private static float GetSuppression(MobMoraleComponent morale, TimeSpan now)
    {
        var elapsed = (float) (now - morale.SuppressionAt - morale.SuppressionHold).TotalSeconds;
        if (elapsed <= 0f)
            return morale.Suppression;

        return MathF.Max(0f, morale.Suppression - morale.SuppressionDecay * elapsed);
    }

    /// <summary>The ally death penalty, fading to nothing over the death memory.</summary>
    private static float GetDeathPenalty(MobMoraleComponent morale, TimeSpan now)
    {
        var memory = (float) morale.AllyDeathMemory.TotalSeconds;
        if (memory <= 0f)
            return 0f;

        var left = 1f - (float) (now - morale.DeathPenaltyAt).TotalSeconds / memory;
        return morale.DeathPenalty * Math.Clamp(left, 0f, 1f);
    }

    /// <summary>The largest steady bonus of a living friendly leader in range.</summary>
    private float GetSteady(EntityUid uid)
    {
        var steady = 0f;
        var own = _transform.GetMapCoordinates(uid);
        var query = EntityQueryEnumerator<MobLeaderComponent, TransformComponent>();
        while (query.MoveNext(out var other, out var leader, out var xform))
        {
            if (other == uid
                || leader.Steady <= steady
                || xform.MapID != own.MapId
                || (_transform.GetWorldPosition(xform) - own.Position).Length() > leader.Range
                || !_mobState.IsAlive(other)
                || !_faction.IsEntityFriendly(uid, other))
                continue;

            steady = leader.Steady;
        }

        return steady;
    }

    /// <summary>The mob's current suppression, from 0 to 1.</summary>
    public float GetSuppression(EntityUid uid)
    {
        return TryComp<MobMoraleComponent>(uid, out var morale) ? GetSuppression(morale, _timing.CurTime) : 0f;
    }

    /// <summary>Recomputes the mob's morale and returns its state, held for at least its minimum time.</summary>
    public MobMoraleState GetState(EntityUid uid)
    {
        if (!TryComp<MobMoraleComponent>(uid, out var morale))
            return MobMoraleState.Steady;

        var state = Evaluate(uid, morale);
        // A mob that can't get away, or that came back, fights on.
        if (state is MobMoraleState.Regroup or MobMoraleState.Flee && _pullBack.MustStay(uid))
            return MobMoraleState.Steady;

        if (state >= MobMoraleState.Flee && _senses.TryGetThreatPosition(uid, out var threat))
            morale.FleeFrom = threat;

        return state;
    }

    /// <summary>Where a fleeing mob last knew its danger to be.</summary>
    public bool TryGetFleeFrom(EntityUid uid, out MapCoordinates position)
    {
        position = MapCoordinates.Nullspace;
        if (!TryComp<MobMoraleComponent>(uid, out var morale)
            || morale.State < MobMoraleState.Flee
            || morale.FleeFrom.MapId == MapId.Nullspace)
            return false;

        position = morale.FleeFrom;
        return true;
    }

    /// <summary>
    /// Whether a fleeing mob is far enough from its danger, with no hostile in sight, to stop running.
    /// </summary>
    public bool IsSafe(EntityUid uid)
    {
        if (!TryComp<MobMoraleComponent>(uid, out var morale)
            || !TryGetFleeFrom(uid, out var from)
            || _senses.Sense(uid) is { HostileVisible: true })
            return false;

        var own = _transform.GetMapCoordinates(uid);
        return own.MapId == from.MapId && (own.Position - from.Position).Length() >= morale.SafeDistance;
    }

    private MobMoraleState Evaluate(EntityUid uid, MobMoraleComponent morale)
    {
        if (morale.LastStand)
            return MobMoraleState.Steady;

        if (morale.State == MobMoraleState.Surrender)
        {
            if (_senses.Sense(uid) is { HostileVisible: true })
                _bark.TryBark(uid, MobBarkKind.Surrendered);

            return MobMoraleState.Surrender;
        }

        var now = _timing.CurTime;
        var suppression = GetSuppression(morale, now);
        var senses = _senses.Sense(uid);
        var allies = senses?.Allies ?? 0;
        var outnumbered = Math.Clamp((senses?.Hostiles ?? 0) - allies - 1, 0, morale.MaxOutnumbered);
        var damage = _ai.Hurt(uid);

        if (now >= morale.NextLeaderCheck)
        {
            morale.NextLeaderCheck = now + LeaderInterval;
            morale.Steadied = GetSteady(uid);
        }

        morale.Morale = morale.Base
            + morale.Steadied
            + morale.AllyBonus * Math.Min(allies, morale.MaxAllies)
            - morale.OutnumberedPenalty * outnumbered
            - morale.DamagePenalty * damage
            - morale.SuppressionPenalty * suppression
            - GetDeathPenalty(morale, now)
            + morale.SquadWeight * (2f * _squad.GetConfidence(uid) - 1f);

        var previous = morale.State;
        var rallied = false;
        if (previous == MobMoraleState.Flee && now - morale.StateSince > morale.FleeMax)
        {
            morale.RallyUntil = now + morale.RallyTime;
            rallied = true;
        }

        var desired = MobMoraleState.Steady;
        var fleeing = previous == MobMoraleState.Flee;
        // A mob gives up only to a hostile it sees, and breaks only with a danger to run from.
        var seesHostile = senses is { HostileVisible: true };
        var threatened = fleeing || senses != null && (senses.Hostile != null || now < senses.ThreatUntil);
        if (morale.CanSurrender
            && seesHostile
            && (morale.Morale < morale.SurrenderBelow
                || _squad.IsSurrendered(uid)
                || fleeing && now - morale.StateSince >= morale.MinHold && IsCaught(morale, senses)))
            desired = MobMoraleState.Surrender;
        else if (now >= morale.RallyUntil
            && (threatened && morale.Morale < morale.FleeBelow + (fleeing ? morale.RecoverMargin : 0f)
                || _squad.IsRouting(uid)
                || _hive.WantsWithdraw(uid)))
            desired = MobMoraleState.Flee;
        else if (allies > 0
            && threatened
            && morale.Morale < morale.RegroupBelow + (previous == MobMoraleState.Regroup ? morale.RecoverMargin : 0f))
            desired = MobMoraleState.Regroup;
        else if (morale.CoverAbove > 0f
            && suppression > (previous == MobMoraleState.Cover ? morale.CoverExit : morale.CoverAbove))
            desired = MobMoraleState.Cover;

        // A squad that routs breaks one mob after another, not all in the same tick.
        if (desired == MobMoraleState.Flee
            && previous != MobMoraleState.Flee
            && morale.BreakStagger > 0f
            && morale.Morale >= morale.FleeBelow
            && _squad.IsRouting(uid))
        {
            if (morale.BreakAt == TimeSpan.Zero)
                morale.BreakAt = now + TimeSpan.FromSeconds(_random.NextFloat(0f, morale.BreakStagger));

            if (now < morale.BreakAt)
                return previous;
        }

        morale.BreakAt = TimeSpan.Zero;
        if (desired == previous || desired < previous && !rallied && now - morale.StateSince < morale.MinHold)
            return previous;

        if (desired == MobMoraleState.Surrender)
            Surrender(uid, morale);
        else if (desired == MobMoraleState.Flee)
            _bark.TryBark(uid, MobBarkKind.Flee);
        else if (desired == MobMoraleState.Regroup)
        {
            _bark.TryBark(uid, MobBarkKind.FallBack);
            _order.RequestSupport(uid);
        }

        _ai.Record(uid, MobDecisionKind.Morale, null, (float) desired);
        morale.State = desired;
        morale.StateSince = now;
        SetSignal(uid, desired);
        return desired;
    }

    /// <summary>Whether a hostile the fleeing mob can see is close enough that running is no use.</summary>
    private static bool IsCaught(MobMoraleComponent morale, MobSensesComponent? senses)
    {
        return senses is { HostileVisible: true } && senses.HostileDistance <= morale.SurrenderDistance;
    }

    /// <summary>Puts the mob's weapons away, throwing what won't fit, and raises its hands.</summary>
    private void Surrender(EntityUid uid, MobMoraleComponent morale)
    {
        var own = _transform.GetMapCoordinates(uid);
        var away = Vector2.UnitX;
        if (_senses.TryGetThreatPosition(uid, out var threat) && threat.MapId == own.MapId)
        {
            var offset = own.Position - threat.Position;
            if (offset.LengthSquared() > 0.01f)
                away = new Angle(MathF.PI / 2f).RotateVec(Vector2.Normalize(offset));
        }

        _inventory.PutAwayHeld(uid, away, morale.ThrowDistance);
        _chat.TryEmoteWithChat(uid, SurrenderEmote, ChatTransmitRange.Normal, hideLog: true, ignoreActionBlocker: true);
        _bark.TryBark(uid, MobBarkKind.Surrender);
    }

    /// <summary>Shows the flee or surrender icon over the mob, or clears it.</summary>
    private void SetSignal(EntityUid uid, MobMoraleState state)
    {
        if (state < MobMoraleState.Flee)
        {
            RemComp<MobMoraleSignalComponent>(uid);
            return;
        }

        var signal = EnsureComp<MobMoraleSignalComponent>(uid);
        var wanted = state == MobMoraleState.Surrender ? MobMoraleSignal.Surrender : MobMoraleSignal.Flee;
        if (signal.Signal == wanted)
            return;

        signal.Signal = wanted;
        Dirty(uid, signal);
    }
}

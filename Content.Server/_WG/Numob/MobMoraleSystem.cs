using Content.Shared.Damage;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Works out each mob's morale and the state it leads to: steady, cover, regroup or flee.</summary>
public sealed partial class MobMoraleSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobSquadSystem _squad = default!;
    [Dependency] private MobCoverSystem _cover = default!;
    [Dependency] private MobOrderSystem _order = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan LeaderInterval = TimeSpan.FromSeconds(1);

    private readonly HashSet<Entity<MobMoraleComponent>> _nearby = new();
    private float _deathRange;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobMoraleComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<MobMoraleComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<MobMoraleComponent, MobNearMissEvent>(OnNearMiss);
        SubscribeLocalEvent<MobStateChangedEvent>(OnMobStateChanged);
    }

    private void OnStartup(Entity<MobMoraleComponent> ent, ref ComponentStartup args)
    {
        _deathRange = MathF.Max(_deathRange, ent.Comp.AllyDeathRange);
    }

    private void OnDamageChanged(Entity<MobMoraleComponent> ent, ref DamageChangedEvent args)
    {
        if (_ai.Enabled && args.DamageIncreased && args.Origin is { } origin && _ai.Attacker(origin) != ent.Owner)
            AddSuppression(ent.Comp, ent.Comp.DamageGain);
    }

    private void OnNearMiss(Entity<MobMoraleComponent> ent, ref MobNearMissEvent args)
    {
        AddSuppression(ent.Comp, ent.Comp.NearMissGain);
    }

    /// <summary>Hits the morale of allies that see a mob go down, or rallies them for an enraging leader.</summary>
    private void OnMobStateChanged(MobStateChangedEvent args)
    {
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

    /// <summary>Living members of the mob's squad other than the fallen one, or null without a squad.</summary>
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
        if (state == MobMoraleState.Flee && _senses.TryGetThreatPosition(uid, out var threat))
            morale.FleeFrom = threat;

        return state;
    }

    /// <summary>Where a fleeing mob last knew its danger to be.</summary>
    public bool TryGetFleeFrom(EntityUid uid, out MapCoordinates position)
    {
        position = MapCoordinates.Nullspace;
        if (!TryComp<MobMoraleComponent>(uid, out var morale)
            || morale.State != MobMoraleState.Flee
            || morale.FleeFrom.MapId == MapId.Nullspace)
            return false;

        position = morale.FleeFrom;
        return true;
    }

    /// <summary>Whether a fleeing mob is far enough from its danger, with no hostile in sight, to stop running.</summary>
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

        var now = _timing.CurTime;
        var suppression = GetSuppression(morale, now);
        var senses = _senses.Sense(uid);
        var allies = senses?.Allies ?? 0;
        var outnumbered = Math.Clamp((senses?.Hostiles ?? 0) - allies - 1, 0, morale.MaxOutnumbered);
        var damage = 0f;
        if (TryComp<DamageableComponent>(uid, out var damageable)
            && _thresholds.TryGetIncapPercentage(uid, damageable.TotalDamage, out var percentage))
            damage = percentage.Value.Float();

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
        if (now >= morale.RallyUntil && morale.Morale < morale.FleeBelow + (previous == MobMoraleState.Flee ? morale.RecoverMargin : 0f))
            desired = MobMoraleState.Flee;
        else if (allies > 0 && morale.Morale < morale.RegroupBelow + (previous == MobMoraleState.Regroup ? morale.RecoverMargin : 0f))
            desired = MobMoraleState.Regroup;
        else if (morale.CoverAbove > 0f && suppression > (previous == MobMoraleState.Cover ? morale.CoverExit : morale.CoverAbove))
            desired = MobMoraleState.Cover;

        if (desired == previous || desired < previous && !rallied && now - morale.StateSince < morale.MinHold)
            return previous;

        if (desired == MobMoraleState.Flee)
            _bark.TryBark(uid, MobBarkKind.Flee);
        else if (desired == MobMoraleState.Regroup)
        {
            _bark.TryBark(uid, MobBarkKind.FallBack);
            _order.RequestSupport(uid);
        }

        _ai.Log(uid, MobDecisionKind.Morale, null, (float) desired);
        morale.State = desired;
        morale.StateSince = now;
        return desired;
    }
}

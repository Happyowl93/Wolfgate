using Content.Shared.Damage;
using Content.Shared.Interaction.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Moves a wary mob between calm, uneasy, hold, flee and fight as hostiles or feared mobs close in.</summary>
public sealed partial class MobWarySystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>How far from a shot warning mobs are looked for. Each one's own notice range still applies.</summary>
    private const float ShotLookup = 30f;
    private const int SampleGap = 3;

    private readonly HashSet<Entity<NpcFactionMemberComponent>> _nearby = new();
    private readonly HashSet<Entity<MobWaryComponent>> _allies = new();
    private readonly HashSet<Entity<MobWaryComponent>> _shotHeard = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobWaryComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<MobWaryComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShutdown(Entity<MobWaryComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Aggroed is { } aggroed)
            _faction.DeAggroEntity(ent.Owner, aggroed);
    }

    private void OnDamageChanged(Entity<MobWaryComponent> ent, ref DamageChangedEvent args)
    {
        if (!_ai.Enabled || !args.DamageIncreased || args.Origin is not { } hit)
            return;

        var origin = _ai.Attacker(hit);
        if (origin == ent.Owner
            || !Exists(origin)
            || !_mobState.IsAlive(ent)
            || _faction.IsEntityFriendly(ent.Owner, origin))
            return;

        ent.Comp.ProvokedUntil = _timing.CurTime + ent.Comp.HoldTime;
        Startle(ent, origin, _transform.GetMapCoordinates(origin), true, true);
    }

    /// <summary>Returns the mob's wary state, updating it when its sense interval is due.</summary>
    public MobWaryState GetState(EntityUid uid)
    {
        if (!TryComp<MobWaryComponent>(uid, out var wary))
            return MobWaryState.Calm;

        var now = _timing.CurTime;
        if (now < wary.NextCheck)
            return wary.State;

        var senses = _senses.Sense(uid);
        wary.NextCheck = now + (senses?.SenseInterval ?? DefaultInterval);
        Evaluate((uid, wary), senses, now);
        return wary.State;
    }

    /// <summary>
    /// Whether the mob only warns this hostile for now: it warns, is not fighting and fears its faction.
    /// </summary>
    public bool HoldsOff(MobWaryComponent wary, EntityUid hostile)
    {
        return wary.Warns
            && wary.State != MobWaryState.Fight
            && hostile != wary.Aggroed
            && _faction.IsMemberOfAny(hostile, wary.Fears);
    }

    /// <summary>
    /// Ends the warning of every warning mob that fears the shooter and sees it fire inside its notice range.
    /// </summary>
    public void HeardShot(EntityUid shooter)
    {
        if (!HasComp<NpcFactionMemberComponent>(shooter))
            return;

        var now = _timing.CurTime;
        var position = _transform.GetMapCoordinates(shooter);
        _shotHeard.Clear();
        _lookup.GetEntitiesInRange(position, ShotLookup, _shotHeard);
        foreach (var mob in _shotHeard)
        {
            var wary = mob.Comp;
            if (!wary.Warns
                || !wary.ShotsProvoke
                || wary.State == MobWaryState.Fight
                || mob.Owner == shooter
                || !_mobState.IsAlive(mob)
                || !_faction.IsMemberOfAny(shooter, wary.Fears))
                continue;

            var own = _transform.GetMapCoordinates(mob);
            if (own.MapId != position.MapId
                || (own.Position - position.Position).Length() > wary.NoticeRange
                || !_senses.CanSee(own, position))
                continue;

            wary.ProvokedUntil = now + wary.HoldTime;
            Startle(mob, shooter, position, true, true);
        }
    }

    /// <summary>Gets where the threat was last seen, unless the mob is calm.</summary>
    public bool TryGetThreat(EntityUid uid, out MapCoordinates position)
    {
        position = MapCoordinates.Nullspace;
        if (!TryComp<MobWaryComponent>(uid, out var wary) || wary.State == MobWaryState.Calm)
            return false;

        position = wary.ThreatPosition;
        return position.MapId != MapId.Nullspace;
    }

    /// <summary>Sets the threat and either reacts to it or makes a calm mob uneasy.</summary>
    public void Startle(Entity<MobWaryComponent> ent, EntityUid? threat, MapCoordinates position, bool react,
        bool spread)
    {
        var now = _timing.CurTime;
        ent.Comp.Threat = threat;
        ent.Comp.ThreatPosition = position;
        ent.Comp.LastSeen = now;

        if (react)
            React(ent, now, spread);
        else if (ent.Comp.State == MobWaryState.Calm)
            Set(ent, MobWaryState.Uneasy, now, spread);
    }

    /// <summary>Corners a fleeing mob with no way out, so it fights a close threat in melee or holds.</summary>
    public void NoRetreat(EntityUid uid)
    {
        if (!TryComp<MobWaryComponent>(uid, out var wary) || wary.State != MobWaryState.Flee)
            return;

        var now = _timing.CurTime;
        wary.CorneredUntil = now + wary.FightTime;
        var own = _transform.GetMapCoordinates(uid);
        var fight = wary.Threat is { } threat
            && Exists(threat)
            && HasComp<MeleeWeaponComponent>(uid)
            && (_transform.GetMapCoordinates(threat).Position - own.Position).Length() <= wary.PanicRange;

        Set((uid, wary), fight ? MobWaryState.Fight : MobWaryState.Hold, now, false);
    }

    /// <summary>
    /// What the mob's react range is multiplied by: less with allies near, more for a threat in the dark and
    /// more the farther the mob is from home.
    /// </summary>
    private float ReactScale(Entity<MobWaryComponent> ent, MobSensesComponent? senses, EntityUid threat,
        MapCoordinates own, TimeSpan now)
    {
        var wary = ent.Comp;
        var scale = 1f;
        if (wary.GroupScale < 1f)
        {
            _allies.Clear();
            _lookup.GetEntitiesInRange(own, wary.NoticeRange, _allies);
            foreach (var ally in _allies)
            {
                if (ally.Owner == ent.Owner || !_mobState.IsAlive(ally)
                    || !_faction.IsEntityFriendly(ent.Owner, ally.Owner))
                    continue;

                scale *= wary.GroupScale;
                if (scale <= wary.GroupFloor)
                    break;
            }

            scale = MathF.Max(scale, wary.GroupFloor);
        }

        if (wary.DarkScale > 1f && senses != null && !_senses.IsLit(threat, senses.LightRange, now))
            scale *= wary.DarkScale;

        if (wary.HomeScale > 0f
            && TryComp<MobLeashComponent>(ent, out var leash)
            && leash.Home.IsValid(EntityManager))
        {
            var home = _transform.ToMapCoordinates(leash.Home);
            if (home.MapId == own.MapId)
                scale *= 1f + MathF.Min(wary.HomeMax, wary.HomeScale * (home.Position - own.Position).Length());
        }

        return scale;
    }

    /// <summary>Finds the nearest visible threat or feared mob and steps the wary state.</summary>
    private void Evaluate(Entity<MobWaryComponent> ent, MobSensesComponent? senses, TimeSpan now)
    {
        var uid = ent.Owner;
        var wary = ent.Comp;
        var own = _transform.GetMapCoordinates(uid);
        var threshold = senses?.StealthThreshold ?? 0f;
        EntityUid? seen = null;
        var seenPosition = MapCoordinates.Nullspace;
        var seenDistance = float.MaxValue;

        if (wary.State != MobWaryState.Calm && wary.Threat is { } current && _mobState.IsAlive(current))
            Consider(current);

        if (wary.Fears.Count > 0)
        {
            _nearby.Clear();
            _lookup.GetEntitiesInRange(own, wary.NoticeRange, _nearby);
            foreach (var other in _nearby)
            {
                if (other.Owner != uid
                    && other.Owner != wary.Threat
                    && _faction.IsMemberOfAny(other.AsNullable(), wary.Fears)
                    && _mobState.IsAlive(other))
                    Consider(other);
            }
        }

        if (senses is { Hostile: { } hostile, HostileVisible: true }
            && senses.HostileDistance <= wary.NoticeRange
            && senses.HostileDistance < seenDistance)
        {
            seen = hostile;
            seenPosition = senses.HostilePosition;
            seenDistance = senses.HostileDistance;
        }

        var react = wary.ReactRange;
        if (seen != null)
        {
            var elapsed = (float) (now - wary.SampleAt).TotalSeconds;
            if (seen == wary.Threat
                && senses != null
                && elapsed > 0f
                && elapsed <= senses.SenseInterval.TotalSeconds * SampleGap
                && (wary.SampleDistance - seenDistance) / elapsed >= senses.RushSpeed)
                react *= wary.RushScale;

            react *= ReactScale(ent, senses, seen.Value, own, now);
            wary.Threat = seen;
            wary.ThreatPosition = seenPosition;
            wary.LastSeen = now;
            wary.SampleDistance = seenDistance;
            wary.SampleAt = now;
        }
        else if (wary.State == MobWaryState.Calm
                 && wary.Reaction == MobWaryReaction.Flee
                 && _senses.TryGetAlert(uid, out var alert, out _))
        {
            _senses.ClearAlert(uid);
            Startle(ent, null, alert, false, false);
            return;
        }

        switch (wary.State)
        {
            case MobWaryState.Calm:
            case MobWaryState.Uneasy:
                if (seen == null)
                {
                    if (wary.State == MobWaryState.Uneasy && now - wary.LastSeen > (senses?.LostGap ?? DefaultInterval))
                        Set(ent, MobWaryState.Calm, now, false);

                    break;
                }

                var pressed = seenDistance <= react
                    || wary.Reaction == MobWaryReaction.Fight
                    && wary.State == MobWaryState.Uneasy
                    && now - wary.StateSince >= wary.Patience;

                if (pressed && CanReact(ent, seen.Value, seenPosition, now))
                {
                    React(ent, now, true);
                }
                else if (wary.State == MobWaryState.Calm)
                {
                    Set(ent, MobWaryState.Uneasy, now, true);
                }
                else if (wary.Warns && now >= wary.NextWarn)
                {
                    wary.NextWarn = now + wary.WarnInterval;
                    _bark.TryBark(uid, MobBarkKind.Warn, target: seen);
                }

                break;
            case MobWaryState.Hold:
                if (seen != null && seenDistance <= react && CanReact(ent, seen.Value, seenPosition, now))
                    React(ent, now, true);
                else if (now - wary.StateSince >= wary.HoldTime)
                    Set(ent, seen != null ? MobWaryState.Uneasy : MobWaryState.Calm, now, false);

                break;
            case MobWaryState.Flee:
                var away = seen != null
                    ? seenDistance
                    : wary.ThreatPosition.MapId == own.MapId
                        ? (wary.ThreatPosition.Position - own.Position).Length()
                        : float.MaxValue;

                if (away >= wary.RunDistance || seen == null && now - wary.LastSeen > wary.HoldTime)
                    Set(ent, MobWaryState.Hold, now, false);

                break;
            case MobWaryState.Fight:
                if (wary.Aggroed is not { } target || !_mobState.IsAlive(target))
                {
                    Set(ent, MobWaryState.Hold, now, false);
                    break;
                }

                if (wary.Reaction == MobWaryReaction.Flee)
                {
                    if (now - wary.StateSince >= wary.FightTime)
                        Set(ent, MobWaryState.Flee, now, false);

                    break;
                }

                if (seen == null && now - wary.LastSeen > wary.HoldTime
                    || !TryComp(target, out TransformComponent? targetXform)
                    || !CanReact(ent, target, _transform.GetMapCoordinates(target, targetXform), now))
                    Set(ent, MobWaryState.Hold, now, false);

                break;
        }

        return;

        void Consider(EntityUid other)
        {
            var position = _transform.GetMapCoordinates(other);
            if (position.MapId != own.MapId)
                return;

            var distance = (position.Position - own.Position).Length();
            if (distance > wary.NoticeRange
                || distance >= seenDistance
                || !_senses.CanSee(own, position)
                || _senses.IsStealthed(other, threshold))
                return;

            seen = other;
            seenPosition = position;
            seenDistance = distance;
        }
    }

    /// <summary>Returns the mob to calm and drops the aggro it took.</summary>
    public void Reset(EntityUid uid)
    {
        if (!TryComp<MobWaryComponent>(uid, out var wary))
            return;

        if (wary.Aggroed is { } aggroed)
            _faction.DeAggroEntity(uid, aggroed);

        wary.Aggroed = null;
        wary.State = MobWaryState.Calm;
        wary.StateSince = _timing.CurTime;
    }

    /// <summary>Whether the mob may react: fleeing, provoked off a hard leash, or the threat in its leash.</summary>
    private bool CanReact(Entity<MobWaryComponent> ent, EntityUid threat, MapCoordinates position, TimeSpan now)
    {
        return ent.Comp.Reaction == MobWaryReaction.Flee
            || now < ent.Comp.ProvokedUntil && !(TryComp<MobLeashComponent>(ent, out var leash) && leash.Hard)
            || TryComp(threat, out TransformComponent? xform) && _ai.IsInsideLeash(ent, xform.GridUid, position);
    }

    /// <summary>Fights if its reaction is Fight, else flees, or holds if cornered, unless already fighting.</summary>
    private void React(Entity<MobWaryComponent> ent, TimeSpan now, bool spread)
    {
        if (ent.Comp.Reaction == MobWaryReaction.Fight)
        {
            Set(ent, MobWaryState.Fight, now, spread);
            return;
        }

        if (ent.Comp.State == MobWaryState.Fight)
            return;

        Set(ent, now < ent.Comp.CorneredUntil ? MobWaryState.Hold : MobWaryState.Flee, now, spread);
    }

    /// <summary>Changes the wary state, swaps aggro and spreads the change to allies when asked.</summary>
    private void Set(Entity<MobWaryComponent> ent, MobWaryState state, TimeSpan now, bool spread)
    {
        var wary = ent.Comp;
        if (wary.State == state)
            return;

        if (wary.Aggroed is { } old)
        {
            _faction.DeAggroEntity(ent.Owner, old);
            _senses.Forget(ent, old);
            wary.Aggroed = null;
        }

        wary.State = state;
        wary.StateSince = now;
        _ai.Record(ent, MobDecisionKind.Wary, wary.ThreatPosition, (float) state);

        switch (state)
        {
            case MobWaryState.Calm:
                wary.Threat = null;
                if (wary.Reaction == MobWaryReaction.Flee)
                    _senses.ClearAlert(ent);

                return;
            case MobWaryState.Hold:
                return;
            case MobWaryState.Uneasy:
                if (wary.Warns)
                {
                    wary.NextWarn = now + wary.WarnInterval;
                    _bark.TryBark(ent, MobBarkKind.Warn, target: wary.Threat);
                }

                if (spread && (wary.NoticeSound ?? CompOrNull<InteractionPopupComponent>(ent)?.InteractSuccessSound) is { } sound)
                    _audio.PlayPvs(sound, ent);

                break;
            case MobWaryState.Fight:
                if (wary.Threat is { } threat && Exists(threat))
                {
                    _faction.AggroEntity(ent.Owner, threat);
                    wary.Aggroed = threat;
                }

                break;
        }

        if (spread)
            Spread(ent);
    }

    /// <summary>Startles allies in alert range that can see the mob and are in a calmer state.</summary>
    private void Spread(Entity<MobWaryComponent> ent)
    {
        if (!TryComp<MobSensesComponent>(ent, out var senses) || senses.AlertRange <= 0f)
            return;

        var own = _transform.GetMapCoordinates(ent);
        var react = ent.Comp.State != MobWaryState.Uneasy;
        _allies.Clear();
        _lookup.GetEntitiesInRange(own, senses.AlertRange, _allies);
        foreach (var ally in _allies)
        {
            if (ally.Owner == ent.Owner
                || ally.Comp.State >= ent.Comp.State
                || !_mobState.IsAlive(ally)
                || !_faction.IsEntityFriendly(ent.Owner, ally.Owner)
                || !_senses.CanSee(_transform.GetMapCoordinates(ally), own))
                continue;

            Startle(ally, ent.Comp.Threat, ent.Comp.ThreatPosition, react, false);
        }
    }
}

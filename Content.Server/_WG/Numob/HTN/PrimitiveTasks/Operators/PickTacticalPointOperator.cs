using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Map.Components;
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.Whitelist;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Which point <see cref="PickTacticalPointOperator"/> picks.</summary>
public enum TacticalPointMode : byte
{
    /// <summary>The alert the mob holds.</summary>
    Investigate,

    /// <summary>A random reachable point, favouring the last heading.</summary>
    Wander,

    /// <summary>The nearest ally.</summary>
    Regroup,

    /// <summary>The hostile's position.</summary>
    Advance,

    /// <summary>The next unsearched tile of the mob's search.</summary>
    Search,

    /// <summary>A facing towards the search origin.</summary>
    Watch,

    /// <summary>A random reachable point in the patrol area visited longest ago.</summary>
    Patrol,

    /// <summary>A facing towards the threat a wary mob watches.</summary>
    Face,

    /// <summary>The leash home, when the mob is outside its leash.</summary>
    Home,

    /// <summary>A facing towards a point the mob glances at.</summary>
    Glance,

    /// <summary>A point in the mob's sight that leads away from the threat.</summary>
    Bolt,

    /// <summary>The mob's slot around its pack's target.</summary>
    Shadow,

    /// <summary>A point out of the lurk target's sight that does not approach it.</summary>
    Lurk,

    /// <summary>A facing towards the hostile or the alert.</summary>
    FaceAlert,

    /// <summary>A facing near where the hostile was last seen.</summary>
    Guard,

    /// <summary>A free point beside a random haunt spot.</summary>
    Haunt,

    /// <summary>The leash home, for a mob going dormant.</summary>
    Return,

    /// <summary>A facing towards the danger a fleeing mob has run far enough from.</summary>
    Safe,

    /// <summary>The nearest tile that would not hurt the mob, for a mob in a hazard.</summary>
    Escape,
}

/// <summary>Picks a point or facing for the mob by <see cref="Mode"/> and writes it to the blackboard.</summary>
public sealed partial class PickTacticalPointOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    private NumobSystem _ai = default!;
    private EntityLookupSystem _lookup = default!;
    private EntityWhitelistSystem _whitelist = default!;
    private MobCoverSystem _cover = default!;
    private MobDormantSystem _dormant = default!;
    private MobHazardSystem _hazard = default!;
    private MobWindowCareSystem _windowCare = default!;
    private MobMoraleSystem _morale = default!;
    private MobLurkSystem _lurk = default!;
    private MobPackSystem _pack = default!;
    private MobPatrolSystem _patrol = default!;
    private MobSearchSystem _search = default!;
    private MobSpotSystem _spots = default!;
    private MobSensesSystem _senses = default!;
    private MobWarySystem _wary = default!;
    private PathfindingSystem _pathfinding = default!;

    /// <summary>The pathfinder for a path request, which is counted.</summary>
    private PathfindingSystem Paths
    {
        get
        {
            _ai.Tally(NumobStat.Paths);
            return _pathfinding;
        }
    }
    private SharedMapSystem _map = default!;
    private SharedTransformSystem _transform = default!;

    /// <summary>What kind of point to pick.</summary>
    [DataField(required: true)]
    public TacticalPointMode Mode;

    /// <summary>How many points or paths Wander, Patrol and Haunt try.</summary>
    [DataField]
    public int Samples;

    /// <summary>Path search limit for Wander and Patrol.</summary>
    [DataField]
    public int Limit;

    /// <summary>Path search limit for Wander when it roams.</summary>
    [DataField]
    public int RoamLimit;

    /// <summary>Chance that Wander uses <see cref="RoamLimit"/>.</summary>
    [DataField]
    public float RoamChance;

    /// <summary>Distance to the nearest ally below which Regroup does not move.</summary>
    [DataField]
    public float MinGain;

    /// <summary>Most paths Bolt tries toward points its threat can't see, before it runs straight away.</summary>
    [DataField]
    public int HiddenPaths;

    /// <summary>Wait before Bolt looks for a point again after it finds none.</summary>
    [DataField]
    public TimeSpan FailCooldown;

    /// <summary>How much Wander favours its last heading.</summary>
    [DataField]
    public float HeadingWeight;

    /// <summary>A distance for Haunt, Lurk and Bolt, or an angle in degrees for Guard and Shadow.</summary>
    [DataField]
    public float Step;

    /// <summary>Distance Haunt keeps from other mobs.</summary>
    [DataField]
    public float Spacing;

    /// <summary>Headings in degrees, off straight away from the threat, that Lurk and Bolt try in order.</summary>
    [DataField]
    public List<float> Angles = new();

    /// <summary>Blackboard key of the heading a wander keeps.</summary>
    [DataField]
    public string HeadingKey = "WanderHeading";

    /// <summary>Blackboard key the picked point goes in.</summary>
    [DataField]
    public string TargetKey = "TacticalCoordinates";

    /// <summary>Blackboard key the path to the point goes in.</summary>
    [DataField]
    public string PathfindKey = NPCBlackboard.PathfindKey;

    /// <summary>Blackboard key of the angle to face at the point.</summary>
    [DataField]
    public string RotateKey = "RotateTarget";

    /// <summary>Blackboard key that tells the move to go straight at the point, for a mob moving off a grid.</summary>
    [DataField]
    public string DirectMoveKey = "DirectMoveTarget";

    /// <summary>Whether the mob walks to the point. It runs once it has a hostile, an alert or a fresh hit.</summary>
    [DataField]
    public bool Walk;

    /// <summary>
    /// Safe mode: face the danger at any distance while it is out of sight, for a mob with nowhere to run.
    /// </summary>
    [DataField]
    public bool Cornered;

    /// <summary>Haunt picks a spot to rest in instead of one to stand by or sit on.</summary>
    [DataField]
    public bool Rest;

    /// <summary>Blackboard key the picked idle spot goes in.</summary>
    [DataField]
    public string SpotKey = "HauntSpot";

    /// <summary>Blackboard key of whether the patrol area the mob walked to last is indoors.</summary>
    [DataField]
    public string RoofedKey = "PatrolRoofed";

    /// <summary>Blackboard key of a point to glance at.</summary>
    [DataField]
    public string GlanceKey = "GlancePoint";

    /// <summary>Blackboard key set when the glance follows an ally's.</summary>
    [DataField]
    public string GlanceFollowKey = "GlanceFollow";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _lookup = sysManager.GetEntitySystem<EntityLookupSystem>();
        _whitelist = sysManager.GetEntitySystem<EntityWhitelistSystem>();
        _cover = sysManager.GetEntitySystem<MobCoverSystem>();
        _dormant = sysManager.GetEntitySystem<MobDormantSystem>();
        _hazard = sysManager.GetEntitySystem<MobHazardSystem>();
        _windowCare = sysManager.GetEntitySystem<MobWindowCareSystem>();
        _morale = sysManager.GetEntitySystem<MobMoraleSystem>();
        _lurk = sysManager.GetEntitySystem<MobLurkSystem>();
        _pack = sysManager.GetEntitySystem<MobPackSystem>();
        _patrol = sysManager.GetEntitySystem<MobPatrolSystem>();
        _search = sysManager.GetEntitySystem<MobSearchSystem>();
        _spots = sysManager.GetEntitySystem<MobSpotSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
        _wary = sysManager.GetEntitySystem<MobWarySystem>();
        _map = sysManager.GetEntitySystem<SharedMapSystem>();
        _pathfinding = sysManager.GetEntitySystem<PathfindingSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        _ai.Tally(NumobStat.PointPicks);

        return Mode switch
        {
            TacticalPointMode.Investigate => PlanInvestigate(owner),
            TacticalPointMode.Regroup => PlanRegroup(owner),
            TacticalPointMode.Advance => await PlanAdvance(owner, blackboard, cancelToken),
            TacticalPointMode.Search => await PlanSearch(owner, blackboard, cancelToken),
            TacticalPointMode.Watch => PlanWatch(owner),
            TacticalPointMode.Wander => await PlanWander(owner, blackboard, cancelToken),
            TacticalPointMode.Patrol => await PlanPatrol(owner, blackboard, cancelToken),
            TacticalPointMode.Face => PlanFace(owner),
            TacticalPointMode.Home => await PlanLeashHome(owner, blackboard, cancelToken),
            TacticalPointMode.Glance => PlanGlance(owner),
            TacticalPointMode.Bolt => await PlanBolt(owner, blackboard, cancelToken),
            TacticalPointMode.Shadow => await PlanShadow(owner, blackboard, cancelToken),
            TacticalPointMode.Lurk => await PlanLurk(owner, blackboard, cancelToken),
            TacticalPointMode.FaceAlert => PlanFaceAlert(owner),
            TacticalPointMode.Guard => PlanGuard(owner),
            TacticalPointMode.Haunt => await PlanHaunt(owner, blackboard, cancelToken),
            TacticalPointMode.Return => await PlanReturn(owner, blackboard, cancelToken),
            TacticalPointMode.Safe => PlanSafe(owner),
            TacticalPointMode.Escape => await PlanEscape(owner, blackboard, cancelToken),
            _ => (false, null),
        };
    }

    /// <summary>
    /// Paths to the hostile. A failed path to an unseen hostile forgets it, a failed path to a seen one is remembered
    /// so the mob does not retry the same spot.
    /// </summary>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanAdvance(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (_senses.Sense(owner) is not { Hostile: not null } senses || !_ai.CanReach(owner, senses.HostilePosition))
            return (false, null);

        var hostile = senses.Hostile;
        var position = senses.HostilePosition;
        if (senses.NoPath == hostile
            && senses.NoPathPosition.MapId == position.MapId
            && (senses.NoPathPosition.Position - position.Position).Length() <= 1f)
            return (false, null);

        var target = _ai.ToGridCoordinates(position);
        var xform = _entManager.GetComponent<TransformComponent>(owner);
        if (_ai.CanMoveInSpace(owner) && (xform.GridUid is not { } ownGrid || _transform.GetGrid(target) != ownGrid))
        {
            senses.NoPath = null;
            return (true, new Dictionary<string, object>
            {
                { TargetKey, target },
                { DirectMoveKey, true },
            });
        }

        var start = xform.Coordinates;
        var path = await Paths.GetPath(owner, start, target, 1.5f, cancelToken, _pathfinding.GetFlags(blackboard));
        if (cancelToken.IsCancellationRequested)
            return (false, null);

        if (path.Result != PathResult.Path || !Safe(owner, path, target))
        {
            _ai.Record(owner, MobDecisionKind.NoPath, position);
            if (!senses.HostileVisible && hostile is { } unseen)
            {
                _senses.Forget(owner, unseen);
                return (false, null);
            }

            senses.NoPath = hostile;
            senses.NoPathPosition = position;
            senses.NoPathAt = _timing.CurTime;
            return (false, null);
        }

        senses.NoPath = null;
        return Result(path, target);
    }

    private (bool Valid, Dictionary<string, object>? Effects) PlanFace(EntityUid owner)
    {
        var own = _transform.GetMapCoordinates(owner);
        if (!_wary.TryGetThreat(owner, out var threat) || threat.MapId != own.MapId)
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { RotateKey, (threat.Position - own.Position).ToWorldAngle() },
        });
    }

    private (bool Valid, Dictionary<string, object>? Effects) PlanFaceAlert(EntityUid owner)
    {
        var own = _transform.GetMapCoordinates(owner);
        MapCoordinates point;
        if (_senses.Sense(owner) is { Hostile: not null } senses)
            point = senses.HostilePosition;
        else if (!_senses.TryGetAlert(owner, out point, out _))
            return (false, null);

        if (point.MapId != own.MapId)
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { RotateKey, (point.Position - own.Position).ToWorldAngle() },
        });
    }

    private (bool Valid, Dictionary<string, object>? Effects) PlanGuard(EntityUid owner)
    {
        var own = _transform.GetMapCoordinates(owner);
        if (!_entManager.TryGetComponent<MobSensesComponent>(owner, out var senses)
            || senses.LastSeenPosition.MapId != own.MapId)
            return (false, null);

        var angle = (senses.LastSeenPosition.Position - own.Position).ToWorldAngle()
            + Angle.FromDegrees(_random.NextFloat(-Step, Step));
        return (true, new Dictionary<string, object>
        {
            { RotateKey, angle },
        });
    }

    /// <summary>
    /// Picks a free idle spot on the home grid. Paths onto a spot to sit on or lie in, or to a point beside a spot to
    /// stand by, with no other mob within Spacing.
    /// </summary>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanHaunt(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!_entManager.TryGetComponent<MobHauntComponent>(owner, out var haunt))
            return (false, null);

        var xform = _entManager.GetComponent<TransformComponent>(owner);
        var own = _transform.GetMapCoordinates(owner, xform);
        var home = _entManager.TryGetComponent<MobLeashComponent>(owner, out var leash) && leash.HomeGrid != null
            ? leash.HomeGrid
            : xform.GridUid;
        if (home == null || !_spots.TryPick((owner, haunt), home.Value, own, Rest, out var spot, out var use))
            return (false, null);

        var flags = _pathfinding.GetFlags(blackboard);
        var spotXform = _entManager.GetComponent<TransformComponent>(spot);
        var centre = _transform.GetMapCoordinates(spot, spotXform);
        if (use.Pose != MobSpotPose.Stand)
        {
            if (!_ai.IsInsideLeash(owner, xform.GridUid, centre))
                return (false, null);

            var seat = spotXform.Coordinates;
            var route = await Paths.GetPath(owner, xform.Coordinates, seat, 1f, cancelToken, flags);
            if (cancelToken.IsCancellationRequested || route.Result != PathResult.Path || !Safe(owner, route, seat))
                return (false, null);

            return (true, new Dictionary<string, object>
            {
                { TargetKey, seat },
                { PathfindKey, route },
                { RotateKey, _transform.GetWorldRotation(spotXform) },
                { SpotKey, spot },
            });
        }

        var taken = new HashSet<Entity<NumobComponent>>();
        for (var i = 0; i < Samples; i++)
        {
            var side = _random.NextAngle().ToVec();
            var point = new MapCoordinates(centre.Position + side * Step, centre.MapId);
            if (!_ai.IsInsideLeash(owner, xform.GridUid, point))
                continue;

            if (i < Samples - 1)
            {
                taken.Clear();
                _lookup.GetEntitiesInRange(point, Spacing, taken);
                taken.Remove((owner, _entManager.GetComponent<NumobComponent>(owner)));
                if (taken.Count > 0)
                    continue;
            }

            var target = _ai.ToGridCoordinates(point);
            var path = await Paths.GetPath(owner, xform.Coordinates, target, 0.5f, cancelToken, flags);
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            if (path.Result != PathResult.Path || !Safe(owner, path, target))
                continue;

            return (true, new Dictionary<string, object>
            {
                { TargetKey, target },
                { PathfindKey, path },
                { RotateKey, (-side).ToWorldAngle() },
                { SpotKey, spot },
            });
        }

        return (false, null);
    }

    private (bool Valid, Dictionary<string, object>? Effects) PlanGlance(EntityUid owner)
    {
        // A glance would end the wait at an idle spot and get the mob up from its seat.
        if (_entManager.HasComponent<NPCSteeringComponent>(owner)
            || _spots.TryGetSpot(owner, out _)
            || !_senses.TryGlance(owner, out var point, out var follow))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { RotateKey, (point.Position - _transform.GetMapCoordinates(owner).Position).ToWorldAngle() },
            { GlanceKey, point },
            { GlanceFollowKey, follow },
        });
    }

    /// <summary>Paths towards the pack slot, circling the target by at most Step degrees at a time.</summary>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanShadow(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!_pack.TryGetSlot(owner, out var slot, out var centre))
            return (false, null);

        var xform = _entManager.GetComponent<TransformComponent>(owner);
        var own = _transform.GetMapCoordinates(owner, xform);
        if ((slot.Position - own.Position).Length() <= 0.75f)
        {
            return (true, new Dictionary<string, object>
            {
                { TargetKey, xform.Coordinates },
            });
        }

        var flags = _pathfinding.GetFlags(blackboard);
        var toSlot = slot.Position - centre.Position;
        var ownAngle = (own.Position - centre.Position).ToAngle();
        var turn = Angle.ShortestDistance(ownAngle, toSlot.ToAngle()).Degrees;
        if (Step > 0f && Step < 90f && Math.Abs(turn) > Step)
        {
            var arc = Angle.FromDegrees(Step * Math.Sign(turn));
            var reach = toSlot.Length() / MathF.Cos((float) Angle.FromDegrees(Step).Theta);
            var arcPoint = new MapCoordinates(centre.Position + (ownAngle + arc).ToVec() * reach, slot.MapId);
            var arcTarget = _ai.ToGridCoordinates(arcPoint);
            var arcPath = await Paths.GetPath(owner, xform.Coordinates, arcTarget, 1f, cancelToken, flags);
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            if (arcPath.Result == PathResult.Path && Safe(owner, arcPath, arcTarget))
                return Result(arcPath, arcTarget);
        }

        var target = _ai.ToGridCoordinates(slot);
        var path = await Paths.GetPath(owner, xform.Coordinates, target, 1f, cancelToken, flags);
        if (cancelToken.IsCancellationRequested)
            return (false, null);

        if (path.Result == PathResult.Path && Safe(owner, path, target))
            return Result(path, target);

        _pack.NoPath(owner);
        return (false, null);
    }

    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanReturn(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var result = _entManager.HasComponent<MobLeashComponent>(owner)
            ? await PlanHome(owner, _entManager.GetComponent<TransformComponent>(owner), blackboard, cancelToken)
            : (false, null);

        if (!result.Valid && !cancelToken.IsCancellationRequested)
            _dormant.NoPath(owner);

        return result;
    }

    /// <summary>Stays put when out of the lurk target's sight, else paths to a point it cannot see.</summary>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanLurk(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (Step <= 0f || !_lurk.TryGetTarget(owner, out var threat))
            return (false, null);

        var xform = _entManager.GetComponent<TransformComponent>(owner);
        var own = _transform.GetMapCoordinates(owner, xform);
        if (!_senses.CanSee(own, threat))
        {
            return (true, new Dictionary<string, object>
            {
                { TargetKey, xform.Coordinates },
            });
        }

        var away = own.Position - threat.Position;
        var distance = away.Length();
        var direction = distance > 0.01f ? away / distance : _random.NextAngle().ToVec();
        var flags = _pathfinding.GetFlags(blackboard);

        foreach (var degrees in Angles)
        {
            var heading = Angle.FromDegrees(degrees).RotateVec(direction);
            for (var step = Step; step >= Step / 2f; step /= 2f)
            {
                var point = new MapCoordinates(own.Position + heading * step, own.MapId);
                if (_senses.CanSee(point, threat))
                    continue;

                var target = _ai.ToGridCoordinates(point);
                var path = await Paths.GetPath(owner, xform.Coordinates, target, 1f, cancelToken, flags);
                if (cancelToken.IsCancellationRequested)
                    return (false, null);

                if (path.Result == PathResult.Path
                    && path.Path.Count > 0
                    && !_senses.PathApproaches(path, threat, distance - 1.5f)
                    && Safe(owner, path, target))
                    return Result(path, target);
            }
        }

        _lurk.NoPath(owner);
        return (false, null);
    }

    /// <summary>Paths away from the threat, steered away from other known hostiles and along with the herd.</summary>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanBolt(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (Step <= 0f
            || !_entManager.TryGetComponent<MobSensesComponent>(owner, out var senses)
            || !_wary.TryGetThreat(owner, out var threat)
            && !_senses.TryGetThreatPosition(owner, out threat)
            && !_morale.TryGetFleeFrom(owner, out threat))
            return (false, null);

        var now = _timing.CurTime;
        if (now < senses.NextRetreatSearch)
            return (false, null);

        var xform = _entManager.GetComponent<TransformComponent>(owner);
        var own = _transform.GetMapCoordinates(owner, xform);
        if (threat.MapId != own.MapId)
            return (false, null);

        var away = own.Position - threat.Position;
        var distance = away.Length();
        var direction = distance > 0.01f ? away / distance : _random.NextAngle().ToVec();
        var spread = Vector2.Zero;
        foreach (var known in senses.Known)
        {
            var off = own.Position - known.Position.Position;
            var length = off.Length();
            if (known.Position.MapId == own.MapId && length > 0.01f)
                spread += off / (length * length);
        }

        if (spread.LengthSquared() > 0.0001f)
        {
            var blended = direction + Vector2.Normalize(spread);
            if (blended.LengthSquared() > 0.0001f)
                direction = Vector2.Normalize(blended);
        }

        if (_senses.TryGetHerdCentre(owner, out var centre, out var cohesion))
        {
            var herdAway = centre - threat.Position;
            if (herdAway.Length() > 0.01f)
            {
                var blended = direction + herdAway.Normalized() * cohesion;
                if (blended.Length() > 0.01f)
                    direction = blended.Normalized();
            }
        }

        var flags = _pathfinding.GetFlags(blackboard);

        // First the points the threat can't see, a few of them, then any the mob sees a way to.
        var hiddenLeft = HiddenPaths;
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var degrees in Angles)
            {
                var heading = Angle.FromDegrees(degrees).RotateVec(direction);
                for (var step = Step; step >= Step / 2f; step /= 2f)
                {
                    var point = new MapCoordinates(own.Position + heading * step, own.MapId);
                    var hidden = !_senses.CanSee(threat, point);
                    if (pass == 0 ? !hidden || hiddenLeft <= 0 : hidden || !_senses.CanSee(own, point))
                        continue;

                    if (pass == 0)
                        hiddenLeft--;

                    var target = _ai.ToGridCoordinates(point);
                    var path = await Paths.GetPath(owner, xform.Coordinates, target, 1f, cancelToken, flags);
                    if (cancelToken.IsCancellationRequested)
                        return (false, null);

                    if (path.Result == PathResult.Path
                        && path.Path.Count > 0
                        && !_senses.PathApproaches(path, threat, distance - 1.5f)
                        && Safe(owner, path, target))
                        return Result(path, target);
                }
            }
        }

        senses.NextRetreatSearch = now + FailCooldown;
        _wary.NoRetreat(owner);
        return (false, null);
    }

    /// <summary>The nearest safe tile, by a path that doesn't step back onto a hazard.</summary>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanEscape(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!_entManager.TryGetComponent<MobHazardComponent>(owner, out var hazard))
            return (false, null);

        var xform = _entManager.GetComponent<TransformComponent>(owner);
        var flags = _pathfinding.GetFlags(blackboard);
        var tries = 0;
        foreach (var target in _hazard.SafeTiles((owner, hazard), _pathfinding))
        {
            if (++tries > Samples)
                break;

            var path = await Paths.GetPath(owner, xform.Coordinates, target, 0.5f, cancelToken, flags);
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            if (path.Result != PathResult.Path || path.Path.Count == 0 || ReentersHazard((owner, hazard), path))
                continue;

            _ai.Record(owner, MobDecisionKind.Escape, _transform.ToMapCoordinates(target));
            return Result(path, target);
        }

        _ai.Record(owner, MobDecisionKind.EscapeFail, _transform.GetMapCoordinates(owner, xform));
        return (false, null);
    }

    /// <summary>Whether the point and path avoid new hazards and smashing a venting window.</summary>
    private bool Safe(EntityUid owner, PathResultEvent path, EntityCoordinates target)
    {
        if (_windowCare.PathBreaksVentingWindow(owner, path))
            return false;

        return !_entManager.TryGetComponent<MobHazardComponent>(owner, out var hazard)
            || !_hazard.IsHazard((owner, hazard), target) && !ReentersHazard((owner, hazard), path);
    }

    /// <summary>Whether the path steps back onto a hazard after leaving the one it starts in.</summary>
    private bool ReentersHazard(Entity<MobHazardComponent> mob, PathResultEvent path)
    {
        var left = false;
        foreach (var node in path.Path)
        {
            var hazard = _hazard.IsHazard((mob, mob.Comp), node.Coordinates);
            if (!hazard)
                left = true;
            else if (left)
                return true;
        }

        return false;
    }

    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanLeashHome(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var xform = _entManager.GetComponent<TransformComponent>(owner);
        if (!_entManager.HasComponent<MobLeashComponent>(owner)
            || _ai.IsInsideLeash(owner, xform.GridUid, _transform.GetMapCoordinates(owner, xform)))
            return (false, null);

        return await PlanHome(owner, xform, blackboard, cancelToken);
    }

    private (bool Valid, Dictionary<string, object>? Effects) PlanSafe(EntityUid owner)
    {
        var held = Cornered ? _senses.Sense(owner) is not { HostileVisible: true } : _morale.IsSafe(owner);
        if (!held || !_morale.TryGetFleeFrom(owner, out var from))
            return (false, null);

        var own = _transform.GetMapCoordinates(owner);
        return (true, new Dictionary<string, object>
        {
            { RotateKey, (from.Position - own.Position).ToWorldAngle() },
        });
    }

    private (bool Valid, Dictionary<string, object>? Effects) PlanWatch(EntityUid owner)
    {
        if (!_entManager.TryGetComponent<MobSearchComponent>(owner, out var search)
            || !_search.TryGetSearch((owner, search), out var state))
            return (false, null);

        var own = _transform.GetMapCoordinates(owner);
        if (own.MapId != state.Origin.MapId)
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { RotateKey, (state.Origin.Position - own.Position).ToWorldAngle() },
        });
    }

    /// <summary>Paths to the search origin, then to the best unsearched tile.</summary>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanSearch(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!_entManager.TryGetComponent<MobSearchComponent>(owner, out var search)
            || !_search.TryGetSearch((owner, search), out var state)
            || !_entManager.TryGetComponent<MapGridComponent>(state.Grid, out var grid))
            return (false, null);

        var xform = _entManager.GetComponent<TransformComponent>(owner);
        var own = _transform.GetMapCoordinates(owner, xform);
        var flags = _pathfinding.GetFlags(blackboard);
        if (!state.OriginVisited)
        {
            var origin = _ai.ToGridCoordinates(state.Origin);
            var originPath = await Paths.GetPath(owner, xform.Coordinates, origin, 1.5f, cancelToken, flags);
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            if (originPath.Result == PathResult.Path && Safe(owner, originPath, origin))
                return Result(originPath, origin);

            state.OriginVisited = true;
        }

        var rays = 0;
        _entManager.TryGetComponent<MobCoverComponent>(owner, out var cover);
        var candidates = new List<(float Distance, Vector2i Tile, EntityCoordinates Coordinates)>();
        foreach (var (tile, _) in _search.GetField(state, (owner, search)))
        {
            if (candidates.Count >= search.Candidates)
                break;

            if (state.Searched.Contains(tile))
                continue;

            var coordinates = _map.GridTileToLocal(state.Grid, grid, tile);
            var point = _transform.ToMapCoordinates(coordinates);
            var distance = (point.Position - own.Position).Length();
            if (distance <= search.LookRange && rays < search.Rays)
            {
                rays++;
                if (_cover.IsExposed(own, point))
                {
                    _search.MarkSeen(state, tile);
                    continue;
                }
            }

            if (!_ai.IsInsideLeash(owner, state.Grid, point))
                continue;

            if (cover != null)
                distance += cover.DangerWeight * _cover.GetDanger(state.Grid, tile, cover.DangerMemory);

            var fromOrigin = point.Position - state.Origin.Position;
            if (state.Heading != Vector2.Zero && fromOrigin.LengthSquared() > 0.01f)
                distance -= search.HeadingWeight * Vector2.Dot(Vector2.Normalize(fromOrigin), state.Heading);

            candidates.Add((distance, tile, coordinates));
        }

        candidates.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        for (var i = 0; i < candidates.Count && i < search.MaxPaths; i++)
        {
            var (_, tile, coordinates) = candidates[i];
            var path = await Paths.GetPath(owner, xform.Coordinates, coordinates, 0.5f, cancelToken, flags);
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            if (path.Result == PathResult.Path && Safe(owner, path, coordinates))
                return Result(path, coordinates);

            _search.MarkSeen(state, tile);
        }

        if (candidates.Count == 0)
            _search.End((owner, search));

        return (false, null);
    }

    /// <summary>Targets the alert, and drops an alert the mob cannot reach or that lies outside its leash.</summary>
    private (bool Valid, Dictionary<string, object>? Effects) PlanInvestigate(EntityUid owner)
    {
        if (!_senses.TryGetAlert(owner, out var alert, out var kind)
            || kind != MobAlertKind.Contact && _entManager.HasComponent<MobSearchComponent>(owner))
            return (false, null);

        var target = _ai.ToGridCoordinates(alert);
        if (!_ai.CanReach(owner, alert) || !_ai.IsInsideLeash(owner, _transform.GetGrid(target), alert))
        {
            _senses.ClearAlert(owner);
            return (false, null);
        }

        return (true, new Dictionary<string, object>
        {
            { TargetKey, target },
        });
    }

    private (bool Valid, Dictionary<string, object>? Effects) PlanRegroup(EntityUid owner)
    {
        if (_senses.Sense(owner)?.NearestAlly is not { } ally
            || !_entManager.TryGetComponent<TransformComponent>(ally, out var allyXform))
            return (false, null);

        var distance = (_transform.GetWorldPosition(allyXform) - _transform.GetWorldPosition(owner)).Length();
        if (distance <= MinGain)
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { TargetKey, allyXform.Coordinates },
        });
    }

    /// <summary>Picks one of the best quarter of random paths inside the leash, by length, heading and herd.</summary>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanWander(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var xform = _entManager.GetComponent<TransformComponent>(owner);
        var own = _transform.GetMapCoordinates(owner, xform);

        if (!_ai.IsInsideLeash(owner, xform.GridUid, own))
            return await PlanHome(owner, xform, blackboard, cancelToken);

        var limit = _random.Prob(RoamChance) ? RoamLimit : Limit;
        var heading = blackboard.TryGetValue<Vector2>(HeadingKey, out var last, _entManager) ? last : Vector2.Zero;
        var candidates = new List<(float Score, PathResultEvent Path, EntityCoordinates Target, Vector2 Direction)>();
        var herded = _senses.TryGetHerdCentre(owner, out var centre, out var cohesion);
        var alignment = 0f;
        if (herded
            && _senses.TryGetHerdHeading(owner, out var herdHeading, out _)
            && _entManager.TryGetComponent<MobHerdComponent>(owner, out var herd))
        {
            heading = herdHeading;
            alignment = herd.Alignment;
        }

        for (var i = 0; i < Samples; i++)
        {
            var path = await Paths.GetRandomPath(owner, 0f, cancelToken, limit,
                _pathfinding.GetFlags(blackboard) & ~PathFlags.Interact);
            if (path.Result != PathResult.Path || path.Path.Count == 0)
                continue;

            var end = path.Path.Last().Coordinates;
            if (!Safe(owner, path, end))
                continue;

            var endMap = _transform.ToMapCoordinates(end);
            if (!_ai.IsInsideLeash(owner, _transform.GetGrid(end), endMap))
                continue;

            var delta = endMap.Position - own.Position;
            var distance = delta.Length();
            if (distance <= 0.01f)
                continue;

            var direction = delta / distance;
            var score = distance * (1f + MathF.Max(HeadingWeight, alignment) * Vector2.Dot(direction, heading));
            if (herded)
                score -= cohesion * (endMap.Position - centre).Length();

            candidates.Add((score, path, end, direction));
        }

        if (candidates.Count == 0)
            return (false, null);

        candidates.Sort(static (a, b) => b.Score.CompareTo(a.Score));
        var pick = candidates[_random.Next(Math.Max(1, candidates.Count / 4))];
        return (true, new Dictionary<string, object>
        {
            { TargetKey, pick.Target },
            { PathfindKey, pick.Path },
            { HeadingKey, pick.Direction },
        });
    }

    /// <summary>
    /// Picks the random path inside the leash that ends in the area no ally has walked for longest. Areas that
    /// matter age twice as fast. An area of the other kind, indoors or outdoors, from the one the mob walked to
    /// last wins over any area of the same kind.
    /// </summary>
    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanPatrol(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!_entManager.TryGetComponent<MobPatrolComponent>(owner, out var patrol))
            return (false, null);

        var xform = _entManager.GetComponent<TransformComponent>(owner);
        var own = _transform.GetMapCoordinates(owner, xform);
        if (!_ai.IsInsideLeash(owner, xform.GridUid, own))
            return await PlanHome(owner, xform, blackboard, cancelToken);

        var now = _timing.CurTime;
        var flags = _pathfinding.GetFlags(blackboard);
        var record = _patrol.Get(owner);
        PathResultEvent? bestPath = null;
        EntityCoordinates bestTarget = default;
        var bestAge = -1d;
        var bestDistance = -1f;
        var bestOther = false;
        var hasLast = blackboard.TryGetValue<bool>(RoofedKey, out var lastRoofed, _entManager);

        for (var i = 0; i < Samples; i++)
        {
            var path = await Paths.GetRandomPath(owner, 0f, cancelToken, Limit, flags);
            if (path.Result != PathResult.Path || path.Path.Count == 0)
                continue;

            var end = path.Path.Last().Coordinates;
            if (!Safe(owner, path, end))
                continue;

            var endMap = _transform.ToMapCoordinates(end);
            if (!_ai.IsInsideLeash(owner, _transform.GetGrid(end), endMap) || !TryGetArea(patrol, end, out var area))
                continue;

            var age = record.Visited.TryGetValue((patrol.AreaSize, area), out var visited)
                ? (now - visited).TotalSeconds
                : NeverWalked;
            if (_transform.GetGrid(end) is { } endGrid && _patrol.Matters(record, endGrid, patrol.AreaSize, area))
                age *= 2;

            var other = hasLast
                && _transform.GetGrid(end) is { } roofGrid
                && _patrol.Roofed(record, roofGrid, patrol.AreaSize, area) != lastRoofed;
            var distance = (endMap.Position - own.Position).Length();
            if (other != bestOther ? bestOther : age < bestAge || age.Equals(bestAge) && distance <= bestDistance)
                continue;

            bestOther = other;
            bestAge = age;
            bestDistance = distance;
            bestPath = path;
            bestTarget = end;
        }

        return Result(bestPath, bestTarget);
    }

    /// <summary>Age in seconds of a patrol area nobody has walked.</summary>
    private const double NeverWalked = 3600;

    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanHome(EntityUid owner,
        TransformComponent xform,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var home = _entManager.GetComponent<MobLeashComponent>(owner).Home;
        var path = await Paths.GetPath(owner, xform.Coordinates, home, 1.5f, cancelToken,
            _pathfinding.GetFlags(blackboard));
        return path.Result == PathResult.Path && Safe(owner, path, home) ? Result(path, home) : (false, null);
    }

    /// <summary>Gets the patrol area that holds the coordinates, in blocks of the patrol's area size.</summary>
    private bool TryGetArea(MobPatrolComponent patrol, EntityCoordinates coordinates, out Vector2i area)
    {
        area = default;
        if (_transform.GetGrid(coordinates) is not { } gridUid
            || !_entManager.TryGetComponent<MapGridComponent>(gridUid, out var grid))
            return false;

        var tile = _map.LocalToTile(gridUid, grid, coordinates);
        var size = (float) Math.Max(1, patrol.AreaSize);
        area = new Vector2i((int) MathF.Floor(tile.X / size), (int) MathF.Floor(tile.Y / size));
        return true;
    }

    private (bool Valid, Dictionary<string, object>? Effects) Result(PathResultEvent? path, EntityCoordinates target)
    {
        if (path == null)
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { TargetKey, target },
            { PathfindKey, path },
        });
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);

        // The stock move task never reads or clears this, so it would stay set for a later move that does read it.
        blackboard.Remove<bool>(DirectMoveKey);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_entManager.TryGetComponent<MobSensesComponent>(owner, out var senses))
            senses.Walk = Walk;

        if (Mode == TacticalPointMode.Patrol)
        {
            StartPatrol(owner, blackboard);
            return;
        }

        if (Mode == TacticalPointMode.Search)
        {
            if (_entManager.TryGetComponent<MobSearchComponent>(owner, out var search)
                && _search.TryGetSearch((owner, search), out var state)
                && _entManager.TryGetComponent<MapGridComponent>(state.Grid, out var grid)
                && blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var goal, _entManager))
            {
                state.OriginVisited = true;
                _search.MarkSeen(state, _map.CoordinatesToTile(state.Grid, grid, goal));
            }

            return;
        }

        if (Mode == TacticalPointMode.Haunt)
        {
            if (blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var point, _entManager))
                _ai.Record(owner, MobDecisionKind.Haunt, _transform.ToMapCoordinates(point));

            if (blackboard.TryGetValue<EntityUid>(SpotKey, out var spot, _entManager)
                && _entManager.TryGetComponent<MobHauntComponent>(owner, out var haunt))
                _spots.Claim((owner, haunt), spot);

            return;
        }

        if (Mode == TacticalPointMode.Glance)
        {
            if (blackboard.TryGetValue<MapCoordinates>(GlanceKey, out var glance, _entManager))
                _senses.StartGlance(owner, glance, blackboard.GetValueOrDefault<bool>(GlanceFollowKey, _entManager));

            return;
        }

        if (Mode != TacticalPointMode.Investigate)
            return;

        if (_entManager.HasComponent<MobSearchComponent>(owner))
            _senses.DowngradeAlert(owner);
        else
            _senses.ClearAlert(owner);
    }

    /// <summary>
    /// Marks the current and target patrol areas walked for the whole grid and drops the oldest past the limit.
    /// </summary>
    private void StartPatrol(EntityUid owner, NPCBlackboard blackboard)
    {
        if (!_entManager.TryGetComponent<MobPatrolComponent>(owner, out var patrol)
            || !blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, _entManager)
            || !TryGetArea(patrol, target, out var area))
            return;

        var now = _timing.CurTime;
        var walked = _patrol.Get(owner).Visited;
        var age = walked.TryGetValue((patrol.AreaSize, area), out var visited)
            ? (float) (now - visited).TotalSeconds
            : -1f;
        if (TryGetArea(patrol, _entManager.GetComponent<TransformComponent>(owner).Coordinates, out var current))
            walked[(patrol.AreaSize, current)] = now;

        walked[(patrol.AreaSize, area)] = now;
        if (_transform.GetGrid(target) is { } grid)
            blackboard.SetValue(RoofedKey, _patrol.Roofed(_patrol.Get(owner), grid, patrol.AreaSize, area));

        while (walked.Count > Math.Max(1, patrol.MaxAreas))
        {
            walked.Remove(walked.MinBy(static pair => pair.Value).Key);
        }

        _ai.Record(owner, MobDecisionKind.Patrol, _transform.ToMapCoordinates(target), age);
    }
}

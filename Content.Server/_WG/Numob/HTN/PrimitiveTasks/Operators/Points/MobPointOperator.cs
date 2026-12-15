using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>A numob operator that picks a point for the mob to move to, and the path there.</summary>
public abstract partial class MobPointOperator : MobOperator
{
    [Dependency] protected IEntityManager EntManager = default!;
    protected NumobSystem Ai = default!;
    protected MobSensesSystem Senses = default!;
    protected MobTacticsSystem Tactics = default!;
    protected PathfindingSystem Pathfinding = default!;
    protected SharedTransformSystem TransformSystem = default!;
    protected MobNavigationSystem Navigation = default!;

    /// <summary>How far past the other grid's port a leg through a dock ends.</summary>
    protected const float WaypointReach = 1f;

    /// <summary>How close to a port or past it counts as there.</summary>
    protected const float WaypointRange = 0.6f;

    /// <summary>MoveToOperator's blackboard key for a walk straight at the point, without a path.</summary>
    protected const string DockDirectKey = NumobBlackboard.DirectMoveTarget;
    internal const string RouteKey = "MobDockRoute";

    /// <summary>The blackboard key the stock move task reads its arrival range from.</summary>
    protected const string MoveRangeKey = "MovementRange";

    /// <summary>Blackboard key the picked point goes in.</summary>
    [DataField]
    public string TargetKey = NumobBlackboard.TacticalCoordinates;

    /// <summary>Blackboard key the path to the point goes in.</summary>
    [DataField]
    public string PathfindKey = NPCBlackboard.PathfindKey;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Ai = sysManager.GetEntitySystem<NumobSystem>();
        Senses = sysManager.GetEntitySystem<MobSensesSystem>();
        Tactics = sysManager.GetEntitySystem<MobTacticsSystem>();
        Pathfinding = sysManager.GetEntitySystem<PathfindingSystem>();
        TransformSystem = sysManager.GetEntitySystem<SharedTransformSystem>();
        Navigation = sysManager.GetEntitySystem<MobNavigationSystem>();
    }

    /// <summary>A mob that cannot move plans no walk. It can still turn.</summary>
    protected override bool MayPlan(EntityUid owner)
    {
        return Ai.CanWalk(owner);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (blackboard.TryGetValue<MobNavigationSystem.DockRoute>(RouteKey, out var route, EntManager))
            Navigation.Started(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), route);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return blackboard.TryGetValue<MobNavigationSystem.DockRoute>(RouteKey, out var route, EntManager)
            && !Navigation.Connected(route) ? HTNOperatorStatus.Failed : HTNOperatorStatus.Finished;
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        if (!blackboard.TryGetValue<MobNavigationSystem.DockRoute>(RouteKey, out var route, EntManager))
            return;

        Navigation.Ended(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), route);
        blackboard.Remove<MobNavigationSystem.DockRoute>(RouteKey);
    }

    /// <summary>A replan to the same point can keep the path already in use.</summary>
    protected bool WalkingTo(EntityUid owner, EntityCoordinates point)
    {
        return EntManager.TryGetComponent<NPCSteeringComponent>(owner, out var steering)
            && steering is { DirectMove: false, Status: SteeringStatus.Moving, CurrentPath.Count: > 0 }
            && steering.Coordinates.Equals(point);
    }

    /// <summary>Ground walkers cannot cross between two disconnected grids.</summary>
    protected bool Disconnected(EntityUid owner, EntityCoordinates goal)
    {
        return EntManager.GetComponent<TransformComponent>(owner).GridUid is { } here
            && TransformSystem.GetGrid(goal) is { } there && here != there && !Ai.CanMoveInSpace(owner);
    }

    /// <summary>The point and the path to it, or no plan when there is no path.</summary>
    protected (bool Valid, Dictionary<string, object>? Effects) Result(PathResultEvent? path, EntityCoordinates target)
    {
        if (path == null)
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { TargetKey, target },
            { PathfindKey, path },
        });
    }

    /// <summary>The point alone, with no path: where the mob stands, or a point the move paths to itself.</summary>
    protected (bool Valid, Dictionary<string, object>? Effects) Target(EntityCoordinates target)
    {
        return (true, new Dictionary<string, object>
        {
            { TargetKey, target },
        });
    }

    /// <summary>A safe path to the mob's leash home, through the docks when home is on a ship docked to the mob's.</summary>
    protected async Task<(bool Valid, Dictionary<string, object>? Effects)> GoHome(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var home = EntManager.GetComponent<MobLeashComponent>(owner).Home;
        if (!home.IsValid(EntManager))
            return (false, null);

        // No path leads home from open space, so a mob that can fly goes straight at it.
        if (EntManager.GetComponent<TransformComponent>(owner).GridUid == null && Ai.CanMoveInSpace(owner))
        {
            return (true, new Dictionary<string, object>
            {
                { TargetKey, home },
                { DockDirectKey, true },
            });
        }

        var leg = Navigation.PlanLeg(owner, home, WaypointReach, out var route);
        if (route is { } crossing)
            return await DockLeg(owner, leg, crossing, blackboard, cancelToken);

        if (Disconnected(owner, home))
            return (false, null);

        var path = await Tactics.PathHome(owner, blackboard, cancelToken);
        return path == null ? (false, null) : Result(path, home);
    }

    /// <summary>
    /// One leg of a walk through a dock (<see cref="MobNavigationSystem.Waypoint"/>): to this grid's port it is pathed,
    /// across onto the other grid it is walked straight.
    /// </summary>
    private protected async Task<(bool Valid, Dictionary<string, object>? Effects)> DockLeg(EntityUid owner,
        EntityCoordinates leg, MobNavigationSystem.DockRoute route, NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        if (xform.GridUid is not { } grid || TransformSystem.GetGrid(leg) != grid)
        {
            return (true, new Dictionary<string, object>
            {
                { TargetKey, leg },
                { RouteKey, route },
                { DockDirectKey, true },
            });
        }

        var effects = new Dictionary<string, object> { { TargetKey, leg }, { RouteKey, route } };
        if (WalkingTo(owner, leg))
            return (true, effects);

        Ai.Tally(NumobStat.Paths);
        var path = await Pathfinding.GetPath(owner, xform.Coordinates, leg, WaypointRange, cancelToken,
            Pathfinding.GetFlags(blackboard));
        if (cancelToken.IsCancellationRequested || path.Result != PathResult.Path || !Navigation.Connected(route)
            || EntManager.Deleted(owner) || !Tactics.Safe(owner, path, leg))
            return (false, null);

        effects[PathfindKey] = path;
        return (true, effects);
    }
}

using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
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
        if (home.IsValid(EntManager) && Navigation.CrossesDock(owner, home, WaypointReach, out var leg))
            return await DockLeg(owner, leg, blackboard, cancelToken);

        var path = await Tactics.PathHome(owner, blackboard, cancelToken);
        return path == null ? (false, null) : Result(path, home);
    }

    /// <summary>
    /// One leg of a walk through a dock (<see cref="MobNavigationSystem.Waypoint"/>): to this grid's port it is pathed,
    /// across onto the other grid it is walked straight.
    /// </summary>
    protected async Task<(bool Valid, Dictionary<string, object>? Effects)> DockLeg(EntityUid owner, EntityCoordinates leg,
        NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        if (xform.GridUid is not { } grid || TransformSystem.GetGrid(leg) != grid)
        {
            return (true, new Dictionary<string, object>
            {
                { TargetKey, leg },
                { DockDirectKey, true },
            });
        }

        var path = await Pathfinding.GetPath(owner, xform.Coordinates, leg, WaypointRange, cancelToken,
            Pathfinding.GetFlags(blackboard));
        if (cancelToken.IsCancellationRequested || path.Result != PathResult.Path)
            return (false, null);

        return Result(path, leg);
    }
}

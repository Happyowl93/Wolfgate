using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Picks where the mob's command sends it: the point to move to, retreat to or hold, or the one it follows or
/// attacks. No plan once it is there. A point on a docked grid goes leg by leg through the ports
/// (<see cref="MobNavigationSystem.Waypoint"/>). A point on the mob's grid with no path tells
/// <see cref="MobCommandSystem"/>, which fails the command if it stays that way.
/// </summary>
[NumobRequires]
public sealed partial class MobPickCommandPointOperator : MobPointOperator
{
    private MobCommandSystem _commands = default!;
    private MobNavigationSystem _navigation = default!;

    /// <summary>How far past the other grid's port a leg through a dock ends.</summary>
    private const float WaypointReach = 1f;

    /// <summary>How close to a port or past it counts as there.</summary>
    private const float WaypointRange = 0.6f;

    /// <summary>MoveToOperator's blackboard key for a walk straight at the point, without a path.</summary>
    private const string DirectMoveKey = "DirectMoveTarget";

    /// <summary>Blackboard key the range that counts as there goes in.</summary>
    [DataField, NumobKey(true)]
    public string RangeKey = "CommandRange";

    public MobPickCommandPointOperator()
    {
        TargetKey = "CommandCoordinates";
    }

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _commands = sysManager.GetEntitySystem<MobCommandSystem>();
        _navigation = sysManager.GetEntitySystem<MobNavigationSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_commands.TryGetGoal(owner, out var goal, out var range) || _commands.AtGoal(owner))
            return (false, null);

        var effects = new Dictionary<string, object>
        {
            { TargetKey, goal },
            { RangeKey, range },
        };

        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var kind = _commands.Kind(owner);
        var fixedPoint = kind is MobCommandKind.Move or MobCommandKind.Retreat or MobCommandKind.Hold;

        // A point on a grid docked to the mob's is walked to leg by leg through the ports, each leg pathed below.
        if (fixedPoint && _navigation.CrossesDock(owner, goal, WaypointReach, out var waypoint))
        {
            goal = waypoint;
            effects[TargetKey] = goal;
            effects[RangeKey] = WaypointRange;
        }

        // A point off the mob's grid, across a dock or with none between, is walked to directly, as MoveToOperator does
        // when it plans; the command's progress watchdog fails it if the mob stops getting closer.
        if (fixedPoint && (xform.GridUid is not { } here || TransformSystem.GetGrid(goal) != here))
            effects[DirectMoveKey] = true;

        // A follow or attack chases a target that moves.
        if (!fixedPoint
            || xform.GridUid is not { } grid
            || TransformSystem.GetGrid(goal) != grid)
            return (true, effects);

        // Already walking a path there.
        if (EntManager.TryGetComponent<NPCSteeringComponent>(owner, out var steering)
            && steering is { DirectMove: false, Status: SteeringStatus.Moving, CurrentPath.Count: > 0 }
            && steering.Coordinates.Equals(goal))
            return (true, effects);

        var path = await Pathfinding.GetPath(owner, xform.Coordinates, goal, range, cancelToken, Pathfinding.GetFlags(blackboard));
        if (cancelToken.IsCancellationRequested)
            return (false, null);

        var reachable = path.Result == PathResult.Path;
        _commands.SetReachable(owner, reachable);
        if (!reachable)
            return (false, null);

        // The walk after takes this path rather than finding it again.
        effects[PathfindKey] = path;
        return (true, effects);
    }
}

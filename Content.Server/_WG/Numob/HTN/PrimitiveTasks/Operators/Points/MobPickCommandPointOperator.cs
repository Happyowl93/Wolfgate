using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Picks where the mob's command sends it: the point to move to, retreat to or hold, or the one it follows or
/// attacks. No plan once it is there. A point on the mob's grid with no path tells <see cref="MobCommandSystem"/>,
/// which fails the command if it stays that way.
/// </summary>
[NumobRequires]
public sealed partial class MobPickCommandPointOperator : MobPointOperator
{
    private MobCommandSystem _commands = default!;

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

        // A follow or attack chases a target that moves, and a point off the mob's grid is walked to directly.
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        if (_commands.Kind(owner) is not (MobCommandKind.Move or MobCommandKind.Retreat or MobCommandKind.Hold)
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

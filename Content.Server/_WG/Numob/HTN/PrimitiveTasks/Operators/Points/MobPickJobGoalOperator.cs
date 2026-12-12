using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Picks where the mob walks for the step its job is at, and the path there. No plan when the job has nowhere to go,
/// or when a goal on the mob's grid has no path, so the branch falls through; such a goal is not tried again for
/// <see cref="Retry"/>. With no job named, the job is the mob's one under way with the highest priority.
/// </summary>
[NumobRequires]
public sealed partial class MobPickJobGoalOperator : MobPointOperator
{
    /// <summary>Blackboard key of the job this plan walks for, so its start and end reach the same job.</summary>
    private const string JobKey = "MobJobGoalJob";

    private MobJobSystem _jobs = default!;

    /// <summary>The job, by the name its system registers. Empty: whichever job the mob has under way.</summary>
    [DataField]
    public string Job = string.Empty;

    /// <summary>Blackboard key the range goes in: the job's, or the one under <see cref="DefaultRangeKey"/> when it gives none.</summary>
    [DataField, NumobKey(true)]
    public string? RangeKey;

    /// <summary>Blackboard key of the range for a step the job gives none for; MoveToOperator's own default.</summary>
    [DataField, NumobKey(false)]
    public string DefaultRangeKey = "MovementRange";

    /// <summary>Whether a goal on the mob's grid needs a path to plan. Off before a move that paths in planning itself.</summary>
    [DataField]
    public bool CheckPath = true;

    /// <summary>How long a goal with no path keeps this node from planning for the mob.</summary>
    [DataField]
    public TimeSpan Retry = TimeSpan.FromSeconds(2);

    public MobPickJobGoalOperator()
    {
        TargetKey = "JobDestination";
    }

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _jobs = sysManager.GetEntitySystem<MobJobSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_jobs.TryResolve(owner, Job, out var job) || !job.Goal(owner, out var goal, out var range))
            return (false, null);

        var reach = range ?? blackboard.GetValueOrDefault<float>(DefaultRangeKey, EntManager);
        var effects = new Dictionary<string, object>
        {
            { TargetKey, goal },
            { JobKey, job.JobName },
        };

        // Always written, so a range left by an earlier step never carries over.
        if (RangeKey != null)
            effects[RangeKey] = reach;

        // A goal off the mob's grid is walked to directly, and one already in reach needs no path. A caller that can't
        // cancel, such as a test stepping the tree outside the planner, would block waiting on the pathfinder.
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        if (!CheckPath
            || !cancelToken.CanBeCanceled
            || xform.GridUid is not { } grid
            || TransformSystem.GetGrid(goal) != grid
            || xform.Coordinates.TryDistance(EntManager, goal, out var distance) && distance <= reach)
            return (true, effects);

        // Already walking a path there.
        if (EntManager.TryGetComponent<NPCSteeringComponent>(owner, out var steering)
            && steering is { DirectMove: false, Status: SteeringStatus.Moving, CurrentPath.Count: > 0 }
            && steering.Coordinates.Equals(goal))
            return (true, effects);

        var path = await Pathfinding.GetPath(owner, xform.Coordinates, goal, reach, cancelToken, Pathfinding.GetFlags(blackboard));
        if (cancelToken.IsCancellationRequested)
            return (false, null);

        if (path.Result != PathResult.Path)
        {
            HoldRetry(owner, Retry);
            return (false, null);
        }

        // The walk after takes this path rather than finding it again.
        effects[PathfindKey] = path;
        return (true, effects);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (TryGetJob(blackboard, out var job))
            job.GoalStarted(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        var found = TryGetJob(blackboard, out var job);
        blackboard.Remove<string>(JobKey);
        if (!found)
            return;

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        job.GoalEnded(owner, _jobs.PlanEnd(owner, blackboard));
    }

    /// <summary>The job this plan walks for: the named one, or the one picked when it was planned.</summary>
    private bool TryGetJob(NPCBlackboard blackboard, out IMobJob job)
    {
        if (Job.Length > 0)
            return _jobs.TryGet(Job, out job);

        if (blackboard.TryGetValue<string>(JobKey, out var name, EntManager))
            return _jobs.TryGet(name, out job);

        job = default!;
        return false;
    }
}

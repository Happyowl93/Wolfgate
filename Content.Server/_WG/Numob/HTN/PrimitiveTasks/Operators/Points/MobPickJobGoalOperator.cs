using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Find the destination and range for the current job step. The job, its step and its assignment revision go on the
/// blackboard, so the step after can tell the assignment changed, and an old plan's end never reaches a newer one.
/// </summary>
[NumobRequires]
public sealed partial class MobPickJobGoalOperator : MobPointOperator
{
    /// <summary>Blackboard key of the job this plan walks for, so its start and end reach the same job.</summary>
    internal const string JobKey = NumobBlackboard.JobGoal;
    internal const string StageKey = NumobBlackboard.JobGoalStage;

    /// <summary>Blackboard key of the assignment revision the walk was planned for.</summary>
    internal const string RevisionKey = "MobJobGoalRevision";

    internal const string WaypointKey = "MobJobWaypoint";
    private MobErrandSystem _errands = default!;
    private MobJobSystem _jobs = default!;

    /// <summary>The job, by the name its system registers. Empty: whichever job the mob has under way.</summary>
    [DataField]
    public string Job = string.Empty;

    /// <summary>With no <see cref="Job"/>, only these jobs. Empty: the filter a <c>MobJobFilterOperator</c> set, else any.</summary>
    [DataField]
    public List<string> Jobs = new();

    /// <summary>With no <see cref="Job"/>, only jobs of these categories. Empty: as <see cref="Jobs"/>.</summary>
    [DataField]
    public List<MobJobCategory> Categories = new();

    /// <summary>Blackboard key the range goes in: the job's, or the one under <see cref="DefaultRangeKey"/> when it gives none.</summary>
    [DataField, NumobKey(true)]
    public string? RangeKey;

    /// <summary>Blackboard key of the range for a step the job gives none for; MoveToOperator's own default.</summary>
    [DataField, NumobKey(false)]
    public string DefaultRangeKey = "MovementRange";

    /// <summary>
    /// Whether a goal on the mob's grid needs a path to plan. A goal with none tells its job (<see cref="IMobJob.GoalUnreachable"/>),
    /// so it can release the target and pick the next. A goal on another grid is walked to directly and needs none.
    /// </summary>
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
        _errands = sysManager.GetEntitySystem<MobErrandSystem>();
        _jobs = sysManager.GetEntitySystem<MobJobSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var filter = MobJobFilterOperator.Resolve(blackboard, Jobs, Categories, EntManager);
        if (!_jobs.TryResolve(owner, Job, filter, out var job, out var stage) || !job.Goal(owner, out var goal, out var range))
            return (false, null);

        var reach = range ?? blackboard.GetValueOrDefault<float>(DefaultRangeKey, EntManager);
        var revision = job.Revision(owner);
        var retry = (RetryKey, job.JobName, revision, stage, goal);
        if (!_errands.MayRetry(owner, retry))
            return (false, null);

        var intermediate = Navigation.CrossesDock(owner, goal, WaypointReach, out var waypoint);
        if (intermediate)
        {
            goal = waypoint;
            reach = WaypointRange;
        }

        var effects = new Dictionary<string, object>
        {
            { TargetKey, goal },
            { WaypointKey, intermediate },
            { JobKey, job.JobName },
            { StageKey, stage },
            { RevisionKey, revision },
        };

        // Always written, so a range left by an earlier step never carries over.
        if (RangeKey != null)
            effects[RangeKey] = reach;

        // A goal off the mob's grid is walked to directly, and one already in reach needs no path. A caller that can't
        // cancel, such as a test stepping the tree outside the planner, would block waiting on the pathfinder. A goal
        // on a tile with no walkable node, such as a wall to mend, has no path to it at all, so the walk finds its own.
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        if (xform.GridUid is not { } grid || TransformSystem.GetGrid(goal) != grid)
        {
            effects[DockDirectKey] = true;
            return (true, effects);
        }

        if (!CheckPath
            || !cancelToken.CanBeCanceled
            || xform.Coordinates.TryDistance(EntManager, goal, out var distance) && distance <= reach
            || Pathfinding.GetPoly(goal) == null)
            return (true, effects);

        // Already walking a path there.
        if (EntManager.TryGetComponent<NPCSteeringComponent>(owner, out var steering)
            && steering is { DirectMove: false, Status: SteeringStatus.Moving, CurrentPath.Count: > 0 }
            && steering.Coordinates.Equals(goal))
            return (true, effects);

        var path = await Pathfinding.GetPath(owner, xform.Coordinates, goal, reach, cancelToken, Pathfinding.GetFlags(blackboard));
        if (cancelToken.IsCancellationRequested || EntManager.Deleted(owner)
            || job.Revision(owner) != revision || job.Stage(owner) != stage)
            return (false, null);

        if (path.Result != PathResult.Path)
        {
            _errands.HoldRetry(owner, retry, Retry);

            // A failure report, not a pick: the job may release the target so the next plan finds another.
            job.GoalUnreachable(owner, MobJobSystem.FailureOf(path.Result));
            _jobs.Invalidate(owner);
            return (false, null);
        }

        // The walk after takes this path rather than finding it again.
        effects[PathfindKey] = path;
        return (true, effects);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (!TryGetJob(blackboard, out var job))
            return;

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var current = job.Revision(owner);
        var planned = blackboard.TryGetValue<int>(RevisionKey, out var revision, EntManager) ? revision : current;

        // A walk planned for an assignment since replaced is dropped by the watch; it never starts the new one.
        var stage = blackboard.TryGetValue<string>(StageKey, out var step, EntManager) ? step : job.Stage(owner);
        _jobs.WalkStarted(owner, job, planned, stage);
        if (planned == current && stage == job.Stage(owner))
            job.GoalStarted(owner);
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        var found = TryGetJob(blackboard, out var job);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var planned = blackboard.TryGetValue<int>(RevisionKey, out var revision, EntManager) ? revision : (int?) null;
        var intermediate = blackboard.GetValueOrDefault<bool>(WaypointKey, EntManager);
        var stageChanged = found && blackboard.TryGetValue<string>(StageKey, out var stage, EntManager)
            && job.Stage(owner) != stage;
        blackboard.Remove<bool>(WaypointKey);
        blackboard.Remove<string>(JobKey);
        blackboard.Remove<string>(StageKey);
        blackboard.Remove<int>(RevisionKey);
        _jobs.WalkEnded(owner);
        if (!found || stageChanged || intermediate && !PlanFailed(blackboard))
            return;

        // An old plan's end must not release the assignment that replaced it.
        if (planned is { } old && old != job.Revision(owner))
            return;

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

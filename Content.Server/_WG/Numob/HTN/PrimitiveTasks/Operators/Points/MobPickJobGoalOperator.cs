using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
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
        Ai.Tally(NumobStat.PointPicks);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var filter = MobJobFilterOperator.Resolve(blackboard, Jobs, Categories, EntManager);
        if (Job.Length > 0)
            return _jobs.TryGet(Job, out var named)
                ? await PlanGoal(owner, named, named.Stage(owner), blackboard, cancelToken)
                : (false, null);

        var index = 0;
        while (!cancelToken.IsCancellationRequested && _jobs.NextCandidate(owner, filter, ref index, out var job, out var stage))
        {
            // Let the stationary branch take a higher-priority step before trying a lower walk.
            if (job.CanActInPlace(owner, stage) && !job.Goal(owner, out _, out _))
                break;

            var result = await PlanGoal(owner, job, stage, blackboard, cancelToken);
            if (result.Valid || EntManager.Deleted(owner))
                return result;
        }

        return (false, null);
    }

    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanGoal(EntityUid owner, IMobJob job,
        string stage, NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (cancelToken.IsCancellationRequested || !job.Goal(owner, out var goal, out var range) || !goal.IsValid(EntManager))
            return (false, null);

        var reach = range ?? blackboard.GetValueOrDefault<float>(DefaultRangeKey, EntManager);
        var revision = job.Revision(owner);
        var retry = (RetryKey, job.JobName, revision, stage, goal);
        if (!_errands.MayRetry(owner, retry))
            return (false, null);

        var destination = goal;
        void Reject(MobJobFailure failure)
        {
            if (EntManager.TryGetComponent<HTNComponent>(owner, out var htn)
                && htn.PlanningJob is { } plan && htn.PlanningToken?.Token == cancelToken)
                (plan.WgPathFailures ??= new()).Add(new MobPathFailure(job, revision, stage, destination, failure, retry, Retry));
        }

        goal = Navigation.PlanLeg(owner, goal, WaypointReach, out var route);

        var effects = new Dictionary<string, object>
        {
            { TargetKey, goal },
            { JobKey, job.JobName },
            { StageKey, stage },
            { RevisionKey, revision },
        };

        if (route is { } crossing)
        {
            effects[RouteKey] = crossing;
            reach = WaypointRange;
        }
        else if (Disconnected(owner, goal))
        {
            Reject(MobJobFailure.Blocked);
            return (false, null);
        }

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
        if (WalkingTo(owner, goal))
            return (true, effects);

        Ai.Tally(NumobStat.Paths);
        var path = await Pathfinding.GetPath(owner, xform.Coordinates, goal, reach, cancelToken, Pathfinding.GetFlags(blackboard));
        if (cancelToken.IsCancellationRequested || EntManager.Deleted(owner)
            || job.Revision(owner) != revision || job.Stage(owner) != stage
            || !job.Goal(owner, out var current, out _) || !current.Equals(destination)
            || route is { } leg && !Navigation.Connected(leg))
            return (false, null);

        if (path.Result != PathResult.Path)
        {
            Reject(MobJobSystem.FailureOf(path.Result));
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
        if (planned == current && stage == job.Stage(owner))
        {
            _jobs.WalkStarted(owner, job, planned, stage);
            job.GoalStarted(owner);
        }
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!TryGetJob(blackboard, out var job)
            || !blackboard.TryGetValue<int>(RevisionKey, out var revision, EntManager) || revision != job.Revision(owner)
            || !blackboard.TryGetValue<string>(StageKey, out var stage, EntManager) || stage != job.Stage(owner))
            return HTNOperatorStatus.Failed;

        return base.Update(blackboard, frameTime);
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        var intermediate = blackboard.ContainsKey(RouteKey);
        base.PlanShutdown(blackboard);
        var found = TryGetJob(blackboard, out var job);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var planned = blackboard.TryGetValue<int>(RevisionKey, out var revision, EntManager) ? revision : (int?) null;
        var started = found && planned is { } startedRevision
            && blackboard.TryGetValue<string>(StageKey, out var step, EntManager)
            && _jobs.WalkEnded(owner, job, startedRevision, step)
            && job.Revision(owner) == startedRevision && job.Stage(owner) == step;
        blackboard.Remove<string>(JobKey);
        blackboard.Remove<string>(StageKey);
        blackboard.Remove<int>(RevisionKey);
        if (!started || intermediate && !PlanFailed(blackboard))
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

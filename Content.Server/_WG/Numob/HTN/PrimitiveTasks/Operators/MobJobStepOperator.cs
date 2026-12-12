using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Run the job step selected during planning. A step after a job walk runs only for the job, step and assignment
/// revision that walk was planned for, named job or not; it fails once the step or the assignment changes.
/// </summary>
[NumobRequires]
public sealed partial class MobJobStepOperator : MobOperator
{
    private const string StageKey = NumobBlackboard.JobStage;
    private const string JobKey = NumobBlackboard.JobStep;
    private const string RevisionKey = "MobJobStepRevision";
    private const string NextKey = "MobJobStepNext";
    private const string ActedKey = "MobJobStepActed";

    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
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

    /// <summary>The least time between two goes at a step that keeps the mob at it. Zero: every update.</summary>
    [DataField]
    public TimeSpan Interval;

    /// <summary>Only run steps that need no destination.</summary>
    [DataField]
    public bool InPlace;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _jobs = sysManager.GetEntitySystem<MobJobSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var invalid = Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));
        var filter = MobJobFilterOperator.Resolve(blackboard, Jobs, Categories, _entManager);
        if (!_jobs.TryResolve(owner, Job, filter, out var job, out var stage))
            return invalid;

        var revision = job.Revision(owner);
        if (InPlace)
        {
            if (!job.CanActInPlace(owner, stage) || job.Goal(owner, out _, out _))
                return invalid;
        }
        else if (blackboard.TryGetValue<string>(MobPickJobGoalOperator.JobKey, out var name, _entManager))
        {
            // After a walk: only the job, step and assignment it was planned for.
            if (name != job.JobName
                || !blackboard.TryGetValue<string>(MobPickJobGoalOperator.StageKey, out var planned, _entManager)
                || planned != stage
                || blackboard.TryGetValue<int>(MobPickJobGoalOperator.RevisionKey, out var walked, _entManager)
                && walked != revision)
                return invalid;
        }
        else if (Job.Length == 0)
            return invalid;

        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((true,
            new Dictionary<string, object> { { StageKey, stage }, { JobKey, job.JobName }, { RevisionKey, revision } }));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!blackboard.TryGetValue<string>(JobKey, out var name, _entManager)
            || !_jobs.TryGet(name, out var job)
            || !blackboard.TryGetValue<string>(StageKey, out var stage, _entManager))
            return HTNOperatorStatus.Failed;

        if (blackboard.GetValueOrDefault<bool>(MobPickJobGoalOperator.WaypointKey, _entManager))
            return HTNOperatorStatus.Finished;

        if (Interval > TimeSpan.Zero)
        {
            var now = _timing.CurTime;
            if (blackboard.TryGetValue<TimeSpan>(NextKey, out var next, _entManager) && now < next)
                return HTNOperatorStatus.Continuing;

            blackboard.SetValue(NextKey, now + Interval);
        }

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);

        // The assignment changed since planning, or the step did before the mob got to it: this plan is for one that
        // is gone. A step that moved on while the mob was at it is over.
        if (blackboard.TryGetValue<int>(RevisionKey, out var revision, _entManager) && job.Revision(owner) != revision)
            return HTNOperatorStatus.Failed;

        if (job.Stage(owner) != stage || InPlace && (!job.CanActInPlace(owner, stage) || job.Goal(owner, out _, out _)))
            return blackboard.ContainsKey(ActedKey) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;

        var htn = _entManager.GetComponentOrNull<HTNComponent>(owner);
        var plan = htn?.Plan;
        var status = job.Act(owner, stage);
        blackboard.SetValue(ActedKey, true);
        _jobs.Invalidate(owner);

        // A step that dropped the plan itself, such as one that puts the brain to sleep, must not hand HTN a
        // finished task of a plan that is gone.
        if (plan != null && htn!.Plan != plan)
            return HTNOperatorStatus.Continuing;

        return status;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<string>(StageKey);
        blackboard.Remove<string>(JobKey);
        blackboard.Remove<int>(RevisionKey);
        blackboard.Remove<TimeSpan>(NextKey);
        blackboard.Remove<bool>(ActedKey);
    }
}

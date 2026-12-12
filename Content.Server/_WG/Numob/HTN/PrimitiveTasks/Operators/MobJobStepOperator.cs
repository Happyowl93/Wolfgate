using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Run the job step selected during planning.</summary>
[NumobRequires]
public sealed partial class MobJobStepOperator : MobOperator
{
    private const string StageKey = "MobJobStage";
    private const string JobKey = "MobJobStepJob";
    private const string NextKey = "MobJobStepNext";

    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    private MobJobSystem _jobs = default!;

    /// <summary>The job, by the name its system registers. Empty: whichever job the mob has under way.</summary>
    [DataField]
    public string Job = string.Empty;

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
        if (!_jobs.TryResolve(owner, Job, out var job))
            return invalid;

        var stage = job.Stage(owner);
        if (InPlace)
        {
            if (job.Goal(owner, out _, out _))
                return invalid;
        }
        else if (Job.Length == 0
                 && (!blackboard.TryGetValue<string>(MobPickJobGoalOperator.JobKey, out var name, _entManager)
                     || name != job.JobName
                     || !blackboard.TryGetValue<string>(MobPickJobGoalOperator.StageKey, out var planned, _entManager)
                     || planned != stage))
            return invalid;

        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((true,
            new Dictionary<string, object> { { StageKey, stage }, { JobKey, job.JobName } }));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!blackboard.TryGetValue<string>(JobKey, out var name, _entManager)
            || !_jobs.TryGet(name, out var job)
            || !blackboard.TryGetValue<string>(StageKey, out var stage, _entManager))
            return HTNOperatorStatus.Failed;

        if (Interval > TimeSpan.Zero)
        {
            var now = _timing.CurTime;
            if (blackboard.TryGetValue<TimeSpan>(NextKey, out var next, _entManager) && now < next)
                return HTNOperatorStatus.Continuing;

            blackboard.SetValue(NextKey, now + Interval);
        }

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Job.Length == 0 && (job.Stage(owner) != stage || InPlace && job.Goal(owner, out _, out _)))
            return HTNOperatorStatus.Failed;

        var htn = _entManager.GetComponentOrNull<HTNComponent>(owner);
        var plan = htn?.Plan;
        var status = job.Act(owner, stage);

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
        blackboard.Remove<TimeSpan>(NextKey);
    }
}

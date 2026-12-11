using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Picks where the mob walks for the step its job is at. No plan when the job has nowhere to go.</summary>
[NumobRequires]
public sealed partial class MobPickJobGoalOperator : MobOperator
{
    private MobJobSystem _jobs = default!;

    /// <summary>The job, by the name its system registers.</summary>
    [DataField(required: true)]
    public string Job = string.Empty;

    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string TargetKey = "JobDestination";

    /// <summary>Blackboard key the range goes in, when the job gives one.</summary>
    [DataField, NumobKey(true)]
    public string? RangeKey;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _jobs = sysManager.GetEntitySystem<MobJobSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!_jobs.TryGet(Job, out var job)
            || !job.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var goal, out var range))
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        var effects = new Dictionary<string, object> { { TargetKey, goal } };
        if (RangeKey != null && range is { } reach)
            effects[RangeKey] = reach;

        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((true, effects));
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (_jobs.TryGet(Job, out var job))
            job.GoalStarted(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        if (_jobs.TryGet(Job, out var job))
            job.GoalEnded(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

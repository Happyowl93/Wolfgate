using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Picks where the mob walks for the step its job is at. No plan when the job has nowhere to go.</summary>
[NumobRequires]
public sealed partial class MobPickJobGoalOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobJobSystem _jobs = default!;

    /// <summary>The job, by the name its system registers.</summary>
    [DataField(required: true)]
    public string Job = string.Empty;

    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string TargetKey = "JobDestination";

    /// <summary>Blackboard key the range goes in: the job's, or the one under <see cref="DefaultRangeKey"/> when it gives none.</summary>
    [DataField, NumobKey(true)]
    public string? RangeKey;

    /// <summary>Blackboard key of the range for a step the job gives none for; MoveToOperator's own default.</summary>
    [DataField, NumobKey(false)]
    public string DefaultRangeKey = "MovementRange";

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
        if (RangeKey != null)
        {
            // Always written, so a range left by an earlier step never carries over.
            effects[RangeKey] = range ?? blackboard.GetValueOrDefault<float>(DefaultRangeKey, _entManager);
        }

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
        if (!_jobs.TryGet(Job, out var job))
            return;

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        job.GoalEnded(owner, _jobs.PlanEnd(owner, blackboard));
    }
}

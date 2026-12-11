using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met while the mob's job, registered with <see cref="MobJobSystem"/>, is at one of the steps.</summary>
[NumobRequires]
public sealed partial class MobJobPrecondition : HTNPrecondition
{
    private MobJobSystem _jobs = default!;

    /// <summary>The job, by the name its system registers.</summary>
    [DataField(required: true)]
    public string Job = string.Empty;

    /// <summary>The steps to match.</summary>
    [DataField(required: true)]
    public List<string> Stages = new();

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _jobs = sysManager.GetEntitySystem<MobJobSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _jobs.TryGet(Job, out var job)
            && Stages.Contains(job.Stage(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

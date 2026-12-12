using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>
/// Met while the mob's job, registered with <see cref="MobJobSystem"/>, is at one of the steps. With no job named, the
/// mob's job under way with the highest priority; with no steps named, any step but <see cref="MobJobSystem.Idle"/>.
/// </summary>
[NumobRequires]
public sealed partial class MobJobPrecondition : HTNPrecondition
{
    private MobJobSystem _jobs = default!;

    /// <summary>The job, by the name its system registers. Empty: whichever job the mob has under way.</summary>
    [DataField]
    public string Job = string.Empty;

    /// <summary>The steps to match. Empty: any step of a job under way.</summary>
    [DataField]
    public List<string> Stages = new();

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _jobs = sysManager.GetEntitySystem<MobJobSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_jobs.TryResolve(owner, Job, out var job))
            return false;

        var stage = job.Stage(owner);
        return Stages.Count > 0 ? Stages.Contains(stage) : stage != MobJobSystem.Idle;
    }
}

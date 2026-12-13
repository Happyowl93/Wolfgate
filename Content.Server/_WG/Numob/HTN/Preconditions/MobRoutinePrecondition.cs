using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob's routine is in one of the listed activities.</summary>
[NumobRequires]
public sealed partial class MobRoutinePrecondition : HTNPrecondition
{
    private MobRoutineSystem _routine = default!;

    /// <summary>The activities that meet it.</summary>
    [DataField(required: true)]
    public List<MobRoutineActivity> Activities = new();

    /// <summary>Whether a mob with no routine meets it.</summary>
    [DataField]
    public bool NoRoutine = true;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _routine = sysManager.GetEntitySystem<MobRoutineSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _routine.TryGetActivity(owner, out var activity) ? Activities.Contains(activity) : NoRoutine;
    }
}

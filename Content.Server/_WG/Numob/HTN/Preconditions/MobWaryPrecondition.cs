using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob's wary state is one of the listed states.</summary>
public sealed partial class MobWaryPrecondition : HTNPrecondition
{
    private MobWarySystem _wary = default!;

    /// <summary>The wary states that meet it.</summary>
    [DataField(required: true)]
    public List<MobWaryState> States = new();

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _wary = sysManager.GetEntitySystem<MobWarySystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return States.Contains(_wary.GetState(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob treats its own wounds in a fight and its treat gap has passed (<see cref="MobItemUseComponent"/>).</summary>
[NumobRequires(typeof(MobItemUseComponent))]
public sealed partial class MobMayTreatPrecondition : HTNPrecondition
{
    private MobItemUseSystem _items = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _items.MayTreat(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

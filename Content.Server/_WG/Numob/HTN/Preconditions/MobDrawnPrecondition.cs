using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met while the mob holds a weapon it drew (<see cref="MobInventorySystem.IsDrawn"/>).</summary>
[NumobRequires(typeof(MobInventoryComponent))]
public sealed partial class MobDrawnPrecondition : HTNPrecondition
{
    private MobInventorySystem _inventory = default!;

    /// <summary>Met while nothing is drawn instead.</summary>
    [DataField]
    public bool Invert;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _inventory.IsDrawn(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) != Invert;
    }
}

using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the held gun is empty, no loaded spare is in reach and an ammo box fits its magazine.</summary>
[NumobRequires]
public sealed partial class MobRefillPrecondition : HTNPrecondition
{
    private MobInventorySystem _inventory = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _inventory.CanRefill(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

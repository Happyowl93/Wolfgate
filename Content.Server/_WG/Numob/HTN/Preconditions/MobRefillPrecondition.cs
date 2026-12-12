using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Requires an empty gun, no loaded spare and a compatible ammo box.</summary>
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

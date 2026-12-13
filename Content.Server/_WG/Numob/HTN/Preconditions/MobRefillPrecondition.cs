using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob's gun is short of ammo, no loaded spare is in reach and an ammo box fits it.</summary>
public sealed partial class MobRefillPrecondition : HTNPrecondition
{
    private MobInventorySystem _inventory = default!;

    /// <summary>Checks for a mob with no fight on, which also fills carried magazines and a gun it put away.</summary>
    [DataField]
    public bool Calm;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Calm ? _inventory.CanTopUp(owner) : _inventory.CanRefill(owner);
    }
}

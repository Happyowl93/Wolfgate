using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met while the mob has no weapon it can use, or with gun set, has lost its gun.</summary>
[NumobRequires(typeof(MobInventoryComponent))]
public sealed partial class MobUnarmedPrecondition : HTNPrecondition
{
    private MobInventorySystem _inventory = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
    }

    /// <summary>Checks for a gun mob with no gun it can fire in hand.</summary>
    [DataField]
    public bool Gun;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Gun ? _inventory.LostGun(owner) : _inventory.IsUnarmed(owner);
    }
}

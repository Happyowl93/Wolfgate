using Content.Server.NPC;
using Content.Server.NPC.HTN;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Draw the best available weapon.</summary>
[NumobRequires]
public sealed partial class MobDrawWeaponOperator : MobOperator
{
    private MobInventorySystem _inventory = default!;

    /// <summary>Also readies the drawn gun.</summary>
    [DataField]
    public bool Ready;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_inventory.TryDraw(owner) && Ready)
            _inventory.TryReady(owner);
        return HTNOperatorStatus.Finished;
    }
}

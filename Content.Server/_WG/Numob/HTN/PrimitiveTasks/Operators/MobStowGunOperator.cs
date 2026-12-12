using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Puts the held dry gun away (<see cref="MobInventorySystem.StowGun"/>).</summary>
[NumobRequires]
public sealed partial class MobStowGunOperator : MobOperator
{
    private MobInventorySystem _inventory = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return _inventory.StowGun(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Failed;
    }
}

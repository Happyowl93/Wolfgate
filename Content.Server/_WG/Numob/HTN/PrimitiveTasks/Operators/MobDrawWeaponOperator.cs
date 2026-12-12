using Content.Server.NPC;
using Content.Server.NPC.HTN;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Draws the mob's best weapon from its draw slots (<see cref="MobInventorySystem.TryDraw"/>), and with
/// <see cref="Ready"/> racks or refills it. Always finishes: bare hands are a valid way to start a fight, and a mob
/// with no inventory has nothing to draw.
/// </summary>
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

using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Takes an advance place while the hostile is hidden, or fails when the mob may not advance.</summary>
[NumobRequires]
public sealed partial class MobClaimAdvanceOperator : MobOperator
{
    private NumobSystem _ai = default!;
    private MobOrderSystem _order = default!;
    private MobSensesSystem _senses = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _order = sysManager.GetEntitySystem<MobOrderSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_senses.Sense(owner) is not { HostileVisible: false } || !_ai.HasGun(owner))
            return HTNOperatorStatus.Finished;

        return _order.MayAdvance(owner) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }
}

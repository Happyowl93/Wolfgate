using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Turns on melee footwork for the mob until the operator shuts down.</summary>
[NumobRequires(typeof(MobMeleeFootworkComponent))]
public sealed partial class MeleeFootworkOperator : MobOperator, IHtnConditionalShutdown
{
    [Dependency] private IEntityManager _entManager = default!;

    /// <summary>When footwork turns off.</summary>
    [DataField]
    public HTNPlanState ShutdownState { get; private set; } = HTNPlanState.PlanFinished;

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        _entManager.EnsureComponent<ActiveMeleeFootworkComponent>(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return HTNOperatorStatus.Finished;
    }

    public void ConditionalShutdown(NPCBlackboard blackboard)
    {
        _entManager.RemoveComponent<ActiveMeleeFootworkComponent>(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

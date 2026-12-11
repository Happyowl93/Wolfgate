using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcIntents.HTN;

/// <summary>A step of an engagement.</summary>
public abstract partial class WGIntentStepOperator : HTNOperator
{
    protected WGNpcIntentSystem Intents = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Intents = sysManager.GetEntitySystem<WGNpcIntentSystem>();
    }
}

/// <summary>Stands with its weapon on the target until the hold-up or the warning is answered or runs out.</summary>
public sealed partial class WGIntentCoverOperator : WGIntentStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var holding = Intents.Phase(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            is WGNpcIntentPhase.Demanding or WGNpcIntentPhase.Warning;
        return holding ? HTNOperatorStatus.Continuing : HTNOperatorStatus.Finished;
    }
}

/// <summary>Takes what its endpoint calls for off the downed target it stands over: their cash and a valuable, or an organ or a limb.</summary>
public sealed partial class WGIntentTakeOperator : WGIntentStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Intents.Take(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>Ends its walk off, wherever that got it; it walks off once for each engagement.</summary>
public sealed partial class WGIntentWalkedOffOperator : WGIntentStepOperator
{
    // The plan's end, not this step's: a walk that found no way through has ended too.
    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        Intents.WalkedOff(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

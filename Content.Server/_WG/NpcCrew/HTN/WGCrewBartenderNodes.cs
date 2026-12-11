using Content.Server._WG.NpcCrew.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>A step of tending the bar.</summary>
public abstract partial class WGCrewBartenderStepOperator : HTNOperator
{
    protected WGCrewBartenderSystem Bartenders = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Bartenders = sysManager.GetEntitySystem<WGCrewBartenderSystem>();
    }
}

/// <summary>Takes a glass from his rack for a new order and pours what this dispenser has for it, until the pour is done.</summary>
public sealed partial class WGCrewBartenderMixOperator : WGCrewBartenderStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Bartenders.Mix(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}

/// <summary>Sets the finished drink on the counter in front of the customer, or hands it over.</summary>
public sealed partial class WGCrewBartenderServeOperator : WGCrewBartenderStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Bartenders.Serve(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>Takes an empty glass off the bar and puts it on his rack.</summary>
public sealed partial class WGCrewBartenderCollectOperator : WGCrewBartenderStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Bartenders.Collect(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

using Content.Server._WG.NpcCrew.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>A step of cooking a dish.</summary>
public abstract partial class WGCrewChefStepOperator : HTNOperator
{
    protected WGCrewChefSystem Chefs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Chefs = sysManager.GetEntitySystem<WGCrewChefSystem>();
    }
}

/// <summary>Takes the dish's next ingredient out of the crate, locker or fridge it is in, or off the floor.</summary>
public sealed partial class WGCrewChefFetchOperator : WGCrewChefStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Chefs.Fetch(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>Puts the ingredients he carries in the appliance, and starts it once they are all in.</summary>
public sealed partial class WGCrewChefLoadOperator : WGCrewChefStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Chefs.Load(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>Stands by the appliance until it is done cooking.</summary>
public sealed partial class WGCrewChefCookOperator : WGCrewChefStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Chefs.Cook(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}

/// <summary>Picks the cooked dish up where the appliance left it.</summary>
public sealed partial class WGCrewChefCollectOperator : WGCrewChefStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Chefs.Collect(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>Puts the dish down on the serving counter and calls it out.</summary>
public sealed partial class WGCrewChefServeOperator : WGCrewChefStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Chefs.Serve(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

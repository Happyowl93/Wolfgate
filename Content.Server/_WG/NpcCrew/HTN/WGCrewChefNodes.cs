using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>Met when the dish the chef is making stands at one of the listed steps.</summary>
public sealed partial class WGCrewChefPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<WGCrewChefStage> Stages = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Stages.Contains(_entManager.System<WGCrewChefSystem>().Stage(owner));
    }
}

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

/// <summary>
/// Picks where the chef walks for the step his dish is at: the stores, the appliance, the dish where it came out or
/// the counter. Gives the dish up when the step can no longer be done.
/// </summary>
public sealed partial class WGCrewPickChefGoalOperator : WGCrewChefStepOperator
{
    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "WGCrewChefDestination";

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!Chefs.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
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

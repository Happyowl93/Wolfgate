using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>Met when the bartender is at one of the listed steps.</summary>
public sealed partial class WGCrewBartenderPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<WGCrewBartenderStage> Stages = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Stages.Contains(_entManager.System<WGCrewBartenderSystem>().Stage(owner));
    }
}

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

/// <summary>
/// Picks where the bartender walks for the step he is at: the next dispenser the drink needs, the counter in front of
/// the customer, or an empty glass on the bar. Starts the next order waiting when none is under way.
/// </summary>
public sealed partial class WGCrewPickBartenderGoalOperator : WGCrewBartenderStepOperator
{
    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "WGCrewBartenderDestination";

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!Bartenders.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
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

using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcIntents.HTN;

/// <summary>Met when the NPC's engagement with its target stands at one of the listed phases.</summary>
public sealed partial class WGIntentPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<WGNpcIntentPhase> Phases = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Phases.Contains(_entManager.System<WGNpcIntentSystem>().Phase(owner));
    }
}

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

/// <summary>Picks where the NPC walks for the phase it is in: up to the one it downed, or off once it is done with them.</summary>
public sealed partial class WGIntentPickGoalOperator : WGIntentStepOperator
{
    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "WGIntentDestination";

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!Intents.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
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

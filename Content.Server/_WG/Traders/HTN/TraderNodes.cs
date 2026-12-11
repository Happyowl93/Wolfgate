using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared._WG.Traders;

namespace Content.Server._WG.Traders.HTN;

/// <summary>Met when a trader who was hurt stands at one of the listed steps of getting away.</summary>
public sealed partial class TraderFleePrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<TraderFleeStage> Stages = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Stages.Contains(_entManager.System<TraderFleeSystem>().Stage(owner));
    }
}

/// <summary>
/// Picks the tile a hurt trader runs to: the safe one farthest from whoever hurt him, as
/// <see cref="TraderFleeSystem"/> chose it. Tells that system when the run ends, so a tile he never reached is not
/// picked again.
/// </summary>
public sealed partial class TraderPickFleeGoalOperator : HTNOperator
{
    private TraderFleeSystem _flee = default!;

    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = TraderFleeSystem.TargetKey;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _flee = sysManager.GetEntitySystem<TraderFleeSystem>();
    }

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!_flee.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        _flee.BeginRun(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        _flee.EndRun(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>Met when a trader with a hunger stands at one of the listed steps with the body he is going for.</summary>
public sealed partial class TraderDevourPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<TraderDevourStage> Stages = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Stages.Contains(_entManager.System<TraderDevourSystem>().Stage(owner));
    }
}

/// <summary>A step of a trader eating someone left dead or dying in his place.</summary>
public abstract partial class TraderDevourStepOperator : HTNOperator
{
    protected TraderDevourSystem Devour = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Devour = sysManager.GetEntitySystem<TraderDevourSystem>();
    }
}

/// <summary>Picks the way to the body he is going for.</summary>
public sealed partial class TraderPickMealGoalOperator : TraderDevourStepOperator
{
    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = TraderDevourComponent.TargetKey;

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!Devour.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
    }
}

/// <summary>Swallows the body he stands over, and stays at it until it is down.</summary>
public sealed partial class TraderDevourEatOperator : TraderDevourStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Devour.Eat(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}

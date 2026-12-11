using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Map;

namespace Content.Server._WG.CavernEncounters.HTN;

/// <summary>Met when what a tunnel raider is doing other than fighting is one of the listed things.</summary>
public sealed partial class WGCavernRaiderPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<WGCavernRaiderStage> Stages = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Stages.Contains(_entManager.System<WGCavernRaiderSystem>().Stage(owner));
    }
}

/// <summary>Met when what the lost surveyor is doing is one of the listed things.</summary>
public sealed partial class WGCavernSurveyorPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<WGCavernSurveyorStage> Stages = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Stages.Contains(_entManager.System<WGCavernSurveyorSystem>().Stage(owner));
    }
}

/// <summary>Met when what a trapped miner is doing is one of the listed things.</summary>
public sealed partial class WGTrappedMinerPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<WGTrappedMinerStage> Stages = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Stages.Contains(_entManager.System<WGTrappedMinerSystem>().Stage(owner));
    }
}

/// <summary>
/// Picks the spot a badly hurt raider runs to, away from whoever hurt him. When the run ends, reached or not, he
/// fights again until he next looks over his shoulder.
/// </summary>
public sealed partial class WGCavernPickRaiderGoalOperator : HTNOperator
{
    private WGCavernRaiderSystem _raiders = default!;

    /// <summary>Blackboard key the spot goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "WGCavernRaiderDestination";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _raiders = sysManager.GetEntitySystem<WGCavernRaiderSystem>();
    }

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!_raiders.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        _raiders.EndRun(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>Picks the spot the surveyor walks off to once he has paid. The walk is over when it ends, reached or not.</summary>
public sealed partial class WGCavernPickSurveyorGoalOperator : HTNOperator
{
    private WGCavernSurveyorSystem _surveyors = default!;

    /// <summary>Blackboard key the spot goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "WGCavernSurveyorDestination";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _surveyors = sysManager.GetEntitySystem<WGCavernSurveyorSystem>();
    }

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!_surveyors.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        _surveyors.EndLeave(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>Takes whoever is leading the surveyor out as the one he follows, for as long as the plan runs.</summary>
public sealed partial class WGCavernSurveyorLeaderOperator : HTNOperator
{
    private WGCavernSurveyorSystem _surveyors = default!;

    /// <summary>Blackboard key the leader goes in, as a spot on them.</summary>
    [DataField, NumobKey(true)]
    public string Key = NPCBlackboard.FollowTarget;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _surveyors = sysManager.GetEntitySystem<WGCavernSurveyorSystem>();
    }

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (_surveyors.Leader(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) is not { } leader)
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, new EntityCoordinates(leader, Vector2.Zero) } }));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        blackboard.Remove<EntityCoordinates>(Key);
    }
}

/// <summary>Picks the spot a miner walks off to once he is dug out. The walk is over when it ends, reached or not.</summary>
public sealed partial class WGPickTrappedMinerGoalOperator : HTNOperator
{
    private WGTrappedMinerSystem _miners = default!;

    /// <summary>Blackboard key the spot goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "WGTrappedMinerDestination";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _miners = sysManager.GetEntitySystem<WGTrappedMinerSystem>();
    }

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!_miners.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        _miners.EndLeave(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>Met when the crewman's work job (a repair, cargo to carry, a machine to tend) stands at one of the listed steps.</summary>
public sealed partial class WGCrewWorkPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<WGCrewWorkStage> Stages = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Stages.Contains(_entManager.System<WGCrewWorkSystem>().Stage(owner));
    }
}

/// <summary>A step of a work job.</summary>
public abstract partial class WGCrewWorkStepOperator : HTNOperator
{
    protected WGCrewWorkSystem Work = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Work = sysManager.GetEntitySystem<WGCrewWorkSystem>();
    }
}

/// <summary>
/// Picks where the crewman walks for the step his job is at: safe air, the thing to mend or take, home with the
/// cargo or the machine to feed; on the way to a docked ship, the next port. Gives the job up when its time or his
/// air has run out.
/// </summary>
public sealed partial class WGCrewPickWorkGoalOperator : WGCrewWorkStepOperator
{
    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "WGCrewWorkDestination";

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!Work.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
    }
}

/// <summary>Picks his repair tool back up.</summary>
public sealed partial class WGCrewWorkFetchToolOperator : WGCrewWorkStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Work.FetchTool(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>Works his tool on the damaged thing in reach until it is whole.</summary>
public sealed partial class WGCrewWorkMendOperator : WGCrewWorkStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Work.Mend(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}

/// <summary>Rebuilds the missing tile or structure in reach with his built-in SRD until it is back.</summary>
public sealed partial class WGCrewWorkRebuildOperator : WGCrewWorkStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Work.Rebuild(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}

/// <summary>Picks the cargo up, out of its locker or crate if it is in one.</summary>
public sealed partial class WGCrewWorkTakeOperator : WGCrewWorkStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Work.Take(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>Puts the cargo he carries down at home.</summary>
public sealed partial class WGCrewWorkUnloadOperator : WGCrewWorkStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Work.Unload(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>Feeds the machine the fuel he carries, swapping a spent jar out first, and switches it on.</summary>
public sealed partial class WGCrewWorkFeedOperator : WGCrewWorkStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Work.Feed(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

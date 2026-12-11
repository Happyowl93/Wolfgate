using Content.Server._WG.NpcCrew.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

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

using Content.Server._WG.NpcCrew.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>A step of taking someone alive.</summary>
public abstract partial class WGCrewGrabStepOperator : HTNOperator
{
    protected WGCrewGrabberSystem Grabbers = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Grabbers = sysManager.GetEntitySystem<WGCrewGrabberSystem>();
    }
}

/// <summary>Swings his baton at the target while they stand within reach, until they go down or step away.</summary>
public sealed partial class WGCrewGrabSwingOperator : WGCrewGrabStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Grabbers.State(owner) != WGCrewGrabState.Standing || !Grabbers.InReach(owner, false))
            return HTNOperatorStatus.Finished;

        Grabbers.Swing(owner);
        return HTNOperatorStatus.Continuing;
    }
}

/// <summary>Cuffs the target while they are down within reach, trying again when the cuffs don't go on.</summary>
public sealed partial class WGCrewGrabCuffOperator : WGCrewGrabStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Grabbers.State(owner) != WGCrewGrabState.Subdued || !Grabbers.InReach(owner, false))
            return HTNOperatorStatus.Finished;

        Grabbers.Cuff(owner);
        return HTNOperatorStatus.Continuing;
    }
}

/// <summary>Puts his weapon away and takes the cuffed target in tow.</summary>
public sealed partial class WGCrewGrabTowOperator : WGCrewGrabStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Grabbers.InReach(owner, false))
            Grabbers.Tow(owner);

        return HTNOperatorStatus.Finished;
    }
}

/// <summary>At the chair, lets go of the prisoner and straps them in, then stands down.</summary>
public sealed partial class WGCrewGrabStrapOperator : WGCrewGrabStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Grabbers.State(owner) != WGCrewGrabState.Towing || !Grabbers.InReach(owner, true))
            return HTNOperatorStatus.Finished;

        return Grabbers.Strap(owner) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}

/// <summary>Stands down from taking someone alive: lets go, puts the baton and the cuffs away.</summary>
public sealed partial class WGCrewGrabStandDownOperator : WGCrewGrabStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        Grabbers.StandDown(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

using System.Threading;
using System.Threading.Tasks;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>Met when the crewman's job of taking someone alive stands at one of the listed states.</summary>
public sealed partial class WGCrewGrabPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField(required: true)]
    public List<WGCrewGrabState> States = new();

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return States.Contains(_entManager.System<WGCrewGrabberSystem>().State(owner));
    }
}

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

/// <summary>Picks where a crewman taking someone alive walks: to the target, or to the chair they end up on.</summary>
public sealed partial class WGCrewPickGrabGoalOperator : WGCrewGrabStepOperator
{
    /// <summary>Walks to the chair, not the target.</summary>
    [DataField]
    public bool Chair;

    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "WGCrewGrabDestination";

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!Grabbers.Goal(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), Chair, out var coordinates))
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));

        return Task.FromResult<(bool, Dictionary<string, object>?)>((true,
            new Dictionary<string, object> { { Key, coordinates } }));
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

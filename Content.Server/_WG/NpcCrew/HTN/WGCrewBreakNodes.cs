using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>A break is due, the ship is on green alert and the role has cover.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewBreakDuePrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _entManager.System<WGCrewDowntimeSystem>().Due(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>The crew member is taking a break.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewOnBreakPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _entManager.System<WGCrewDowntimeSystem>().OnBreak(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>Announce a break and schedule the next one.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewStartBreakOperator : HTNOperator
{
    private WGCrewDowntimeSystem _downtime = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _downtime = sysManager.GetEntitySystem<WGCrewDowntimeSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        _downtime.StartBreak(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return HTNOperatorStatus.Finished;
    }
}

/// <summary>End the break and resume duty.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewEndBreakOperator : HTNOperator
{
    private WGCrewDowntimeSystem _downtime = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _downtime = sysManager.GetEntitySystem<WGCrewDowntimeSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        _downtime.FinishBreak(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

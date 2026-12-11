using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>
/// Met when the crewman's next break has come up and he has nothing better to do: Code Green, aboard his own ship, no
/// fight, job, patient, pest or order on, and nobody else of his role away on a break.
/// </summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewBreakDuePrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _entManager.System<WGCrewDowntimeSystem>().Due(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>Met while the crewman is on a break.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewOnBreakPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _entManager.System<WGCrewDowntimeSystem>().OnBreak(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>Puts the crewman on a break, with a word about it, and sets when his next one comes up.</summary>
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

/// <summary>Ends the crewman's break: back to work.</summary>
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

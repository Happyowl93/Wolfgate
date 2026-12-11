using Content.Server._WG.NpcCrew.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>A step of a medic's care for his patient.</summary>
public abstract partial class WGCrewMedicStepOperator : HTNOperator
{
    protected WGCrewMedicSystem Medics = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Medics = sysManager.GetEntitySystem<WGCrewMedicSystem>();
    }

    /// <summary>Finished when the step is over, Continuing while he stays at it.</summary>
    protected static HTNOperatorStatus Status(bool done)
    {
        return done ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}

/// <summary>Sets the patient he carries down at the bed, morgue drawer, autodoc or operating table and puts them in it.</summary>
public sealed partial class WGCrewMedicPutDownOperator : WGCrewMedicStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Status(Medics.PutDown(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

/// <summary>Attends the autodoc his patient is in: stocks it, starts its runs, and takes the patient out when it is done.</summary>
public sealed partial class WGCrewMedicAttendPodOperator : WGCrewMedicStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Status(Medics.AttendPod(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

/// <summary>Operates on the patient on his table a step at a time, then takes them back to a bed.</summary>
public sealed partial class WGCrewMedicOperateOperator : WGCrewMedicStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Status(Medics.Operate(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

/// <summary>Takes hold again of a patient who slipped his hold on the way, or lets them be after a few tries.</summary>
public sealed partial class WGCrewMedicTakeHoldOperator : WGCrewMedicStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Status(Medics.TakeHoldAgain(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

/// <summary>Picks a free bed for a downed patient, or a morgue drawer for the dead, and picks them up.</summary>
public sealed partial class WGCrewMedicTakeInOperator : WGCrewMedicStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Status(Medics.TakeIn(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

/// <summary>Takes a bed patient the autodoc could help off the bed and to a free pod.</summary>
public sealed partial class WGCrewMedicToPodOperator : WGCrewMedicStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Status(Medics.TakeToPod(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

/// <summary>Takes a bed patient who needs surgery to a free operating table, when no pod is free.</summary>
public sealed partial class WGCrewMedicToTableOperator : WGCrewMedicStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Status(Medics.TakeToTable(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

/// <summary>Treats the patient where they lie, the most urgent thing first, until nothing he can do here is left.</summary>
public sealed partial class WGCrewMedicTreatOperator : WGCrewMedicStepOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Status(Medics.Tend(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

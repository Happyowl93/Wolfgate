using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Uses the held item on an ally in reach until it does nothing more for the ally.</summary>
[NumobRequires(typeof(MobAidComponent))]
public sealed partial class MobTreatOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobAidSystem _aid = default!;
    private SharedDoAfterSystem _doAfter = default!;
    private SharedInteractionSystem _interaction = default!;

    /// <summary>Blackboard key of the item.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>Blackboard key of the ally.</summary>
    [DataField]
    public string PatientKey = "Patient";

    /// <summary>Blackboard key of the first do-after this visit could have started.</summary>
    [DataField]
    public string DoAfterKey = "AidDoAfter";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _aid = sysManager.GetEntitySystem<MobAidSystem>();
        _doAfter = sysManager.GetEntitySystem<SharedDoAfterSystem>();
        _interaction = sysManager.GetEntitySystem<SharedInteractionSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (blackboard.TryGetValue<EntityUid>(PatientKey, out var patient, _entManager))
            _aid.Begin(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), patient);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager)
            || !blackboard.TryGetValue<EntityUid>(PatientKey, out var patient, _entManager)
            || !_entManager.EntityExists(patient)
            || !_entManager.TryGetComponent<DoAfterComponent>(owner, out var doAfter))
            return HTNOperatorStatus.Failed;

        if (blackboard.TryGetValue<ushort>(DoAfterKey, out var running, _entManager)
            && _doAfter.GetStatus(owner, running, doAfter) == DoAfterStatus.Running)
        {
            // A healing item repeats by itself. Stop it once the ally no longer needs it, so none is wasted.
            if (!_aid.StillNeeds(owner, patient, item))
                _doAfter.Cancel(owner, running, doAfter);

            return HTNOperatorStatus.Continuing;
        }

        if (!_aid.StillNeeds(owner, patient, item))
            return HTNOperatorStatus.Finished;

        if (!_interaction.InRangeUnobstructed(owner, patient))
        {
            _aid.Miss(owner, patient);
            return HTNOperatorStatus.Failed;
        }

        var next = doAfter.NextId;
        if (!_aid.Treat(owner, patient, item))
            return HTNOperatorStatus.Failed;

        if (_doAfter.GetStatus(owner, next, doAfter) == DoAfterStatus.Running)
            blackboard.SetValue(DoAfterKey, next);

        return HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<ushort>(DoAfterKey);
        End(blackboard);
    }

    // The plan can stop before this step, with the item in hand and the gun put away, so the visit ends here too.
    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        End(blackboard);
        blackboard.Remove<EntityUid>(Key);
        blackboard.Remove<EntityUid>(PatientKey);
    }

    private void End(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager)
            && blackboard.TryGetValue<EntityUid>(PatientKey, out var patient, _entManager))
            _aid.End(owner, patient, item);
    }
}

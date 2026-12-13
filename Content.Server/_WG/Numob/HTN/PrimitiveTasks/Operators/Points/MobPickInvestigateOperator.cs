using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Pick a reachable alert within the leash.</summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobPickInvestigateOperator : MobPointOperator
{
    private const string AlertKey = "MobInvestigation";
    private readonly record struct Alert(EntityCoordinates Position, MobAlertKind Kind, TimeSpan Until);

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        Ai.Tally(NumobStat.PointPicks);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return Task.FromResult(PickAlert(owner));
    }

    private (bool Valid, Dictionary<string, object>? Effects) PickAlert(EntityUid owner)
    {
        if (!Senses.TryGetAlert(owner, out var alert, out var kind)
            || kind != MobAlertKind.Contact && EntManager.HasComponent<MobSearchComponent>(owner))
            return (false, null);

        var target = Ai.ToGridCoordinates(alert);
        if (!Ai.CanReach(owner, alert) || !Ai.IsInsideLeash(owner, TransformSystem.GetGrid(target), alert))
            return (false, null);

        var senses = EntManager.GetComponent<MobSensesComponent>(owner);
        return (true, new Dictionary<string, object>
        {
            { TargetKey, target },
            { AlertKey, new Alert(senses.AlertPosition, kind, senses.AlertUntil) },
        });
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        // An alert heard while planning must remain for the next search.
        if (!blackboard.TryGetValue<Alert>(AlertKey, out var planned, EntManager))
            return;

        blackboard.Remove<Alert>(AlertKey);
        if (!EntManager.TryGetComponent<MobSensesComponent>(owner, out var senses)
            || planned != new Alert(senses.AlertPosition, senses.AlertKind, senses.AlertUntil))
            return;

        if (EntManager.HasComponent<MobSearchComponent>(owner))
            Senses.DowngradeAlert(owner);
        else
            Senses.ClearAlert(owner);
    }
}

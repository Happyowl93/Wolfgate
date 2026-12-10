using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Targets the alert, and drops an alert the mob cannot reach or that lies outside its leash.</summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobPickInvestigateOperator : MobPointOperator
{
    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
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
        {
            Senses.ClearAlert(owner);
            return (false, null);
        }

        return Target(target);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (EntManager.HasComponent<MobSearchComponent>(owner))
            Senses.DowngradeAlert(owner);
        else
            Senses.ClearAlert(owner);
    }
}

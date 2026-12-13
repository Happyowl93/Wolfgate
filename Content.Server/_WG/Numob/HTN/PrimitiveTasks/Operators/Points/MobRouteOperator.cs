using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Walk to the current configured stop in grid space.</summary>
[NumobRequires(typeof(MobPatrolComponent))]
public sealed partial class MobRouteOperator : MobPointOperator
{
    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        Ai.Tally(NumobStat.PointPicks);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var patrol = EntManager.GetComponent<MobPatrolComponent>(owner);
        return Task.FromResult<(bool, Dictionary<string, object>?)>(
            patrol.Index < patrol.Route.Count && patrol.Origin.IsValid(EntManager)
                ? Target(new EntityCoordinates(patrol.Origin.EntityId, patrol.Origin.Position + patrol.Route[patrol.Index].Offset))
                : (false, null));
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!PlanFailed(blackboard) || !EntManager.TryGetComponent<MobPatrolComponent>(owner, out var patrol))
            return;

        EntManager.System<MobPatrolSystem>().Advance(patrol, true);
        HoldRetry(owner, TimeSpan.FromSeconds(1));
    }
}

/// <summary>Keep the current stop until its wait ends.</summary>
[NumobRequires(typeof(MobPatrolComponent))]
public sealed partial class MobArriveOperator : MobOperator
{
    [Dependency] private IEntityManager _entities = default!;

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entities.TryGetComponent<MobPatrolComponent>(owner, out var patrol))
            return HTNOperatorStatus.Failed;

        return _entities.System<MobPatrolSystem>().Advance(patrol, false)
            ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}

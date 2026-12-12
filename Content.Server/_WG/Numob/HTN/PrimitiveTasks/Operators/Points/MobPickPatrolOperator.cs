using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Picks the best patrol point a module gives (<see cref="MobPatrolPointsEvent"/>); with none, no plan.</summary>
[NumobRequires(typeof(MobPatrolComponent))]
public sealed partial class MobPickPatrolOperator : MobPointOperator
{
    private readonly List<EntityCoordinates> _points = new();

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        _points.Clear();
        var given = new MobPatrolPointsEvent(_points);
        EntManager.EventBus.RaiseLocalEvent(owner, ref given);
        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>(
            _points.Count == 0 ? (false, null) : Target(_points[0]));
    }

    /// <summary>Tells the module which point the mob set out for.</summary>
    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, EntManager))
            return;

        var picked = new MobPatrolPickedEvent(target);
        EntManager.EventBus.RaiseLocalEvent(owner, ref picked);
        Ai.Log(owner, MobDecisionKind.Patrol, TransformSystem.ToMapCoordinates(target));
    }
}

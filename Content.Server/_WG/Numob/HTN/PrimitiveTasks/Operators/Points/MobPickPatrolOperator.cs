using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

// TODO: incomplete, see the Todo section in Docs/_WG/Numob/README.md.
/// <summary>
/// Picks the patrol point a module gives (<see cref="MobPatrolPointsEvent"/>), else the random path inside the leash
/// that ends in the area visited longest ago.
/// </summary>
[NumobRequires(typeof(MobPatrolComponent))]
public sealed partial class MobPickPatrolOperator : MobPointOperator
{
    [Dependency] private IGameTiming _timing = default!;

    private readonly List<EntityCoordinates> _points = new();

    /// <summary>How many random paths to try.</summary>
    [DataField]
    public int Samples;

    /// <summary>Path search limit.</summary>
    [DataField]
    public int Limit;

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        _points.Clear();
        var given = new MobPatrolPointsEvent(_points);
        EntManager.EventBus.RaiseLocalEvent(owner, ref given);
        if (given.Handled)
            return _points.Count == 0 ? (false, null) : Target(_points[0]);

        var patrol = EntManager.GetComponent<MobPatrolComponent>(owner);
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var own = TransformSystem.GetMapCoordinates(owner, xform);
        if (!Ai.IsInsideLeash(owner, xform.GridUid, own))
            return await GoHome(owner, blackboard, cancelToken);

        var now = _timing.CurTime;
        var flags = Pathfinding.GetFlags(blackboard);
        PathResultEvent? bestPath = null;
        EntityCoordinates bestTarget = default;
        var bestAge = -1d;
        var bestDistance = -1f;

        for (var i = 0; i < Samples; i++)
        {
            var path = await Pathfinding.GetRandomPath(owner, 0f, cancelToken, Limit, flags);
            if (path.Result != PathResult.Path || path.Path.Count == 0)
                continue;

            var end = path.Path.Last().Coordinates;
            if (!Tactics.Safe(owner, path, end))
                continue;

            var endMap = TransformSystem.ToMapCoordinates(end);
            if (!Ai.IsInsideLeash(owner, TransformSystem.GetGrid(end), endMap) || !Tactics.TryGetArea(patrol, end, out var area))
                continue;

            var age = patrol.Visited.TryGetValue(area, out var visited) ? (now - visited).TotalSeconds : double.MaxValue;
            var distance = (endMap.Position - own.Position).Length();
            if (age < bestAge || age.Equals(bestAge) && distance <= bestDistance)
                continue;

            bestAge = age;
            bestDistance = distance;
            bestPath = path;
            bestTarget = end;
        }

        return Result(bestPath, bestTarget);
    }

    /// <summary>Marks the current and target patrol areas visited and drops the oldest past the limit.</summary>
    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!EntManager.TryGetComponent<MobPatrolComponent>(owner, out var patrol)
            || !blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, EntManager))
            return;

        var picked = new MobPatrolPickedEvent(target);
        EntManager.EventBus.RaiseLocalEvent(owner, ref picked);
        if (!Tactics.TryGetArea(patrol, target, out var area))
            return;

        var now = _timing.CurTime;
        var age = patrol.Visited.TryGetValue(area, out var visited) ? (float) (now - visited).TotalSeconds : -1f;
        if (Tactics.TryGetArea(patrol, EntManager.GetComponent<TransformComponent>(owner).Coordinates, out var current))
            patrol.Visited[current] = now;

        patrol.Visited[area] = now;
        while (patrol.Visited.Count > Math.Max(1, patrol.MaxAreas))
        {
            patrol.Visited.Remove(patrol.Visited.MinBy(static pair => pair.Value).Key);
        }

        Ai.Log(owner, MobDecisionKind.Patrol, TransformSystem.ToMapCoordinates(target), age);
    }
}

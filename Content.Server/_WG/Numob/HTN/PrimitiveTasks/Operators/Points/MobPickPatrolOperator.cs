using System.Linq;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Select the highest-rated patrol point.</summary>
[NumobRequires(typeof(MobPatrolComponent))]
public sealed partial class MobPickPatrolOperator : MobPointOperator
{
    private readonly List<EntityCoordinates> _points = new();

    [Dependency] private IGameTiming _timing = default!;
    private MobMemorySystem _memory = default!;
    private MobPatrolSystem _patrol = default!;
    private SharedMapSystem _map = default!;
    private const double NeverWalked = 3600;
    private const string RoofedKey = "PatrolRoofed";
    [DataField] public int Samples = 6;
    [DataField] public int Limit = 200;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _memory = sysManager.GetEntitySystem<MobMemorySystem>();
        _patrol = sysManager.GetEntitySystem<MobPatrolSystem>();
        _map = sysManager.GetEntitySystem<SharedMapSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        Ai.Tally(NumobStat.PointPicks);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        _points.Clear();
        var given = new MobPatrolPointsEvent(_points);
        EntManager.EventBus.RaiseLocalEvent(owner, ref given);
        if (_points.Count > 0)
            return Target(_points[0]);

        // Crew, like fixed routes, have their own destinations even when none are free.
        var patrol = EntManager.GetComponent<MobPatrolComponent>(owner);
        if (!patrol.Roam || patrol.Route.Count != 0)
            return (false, null);

        return await PlanPatrol(owner, blackboard, cancelToken);
    }

    /// <summary>Tells the module which point the mob set out for.</summary>
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, EntManager))
            return HTNOperatorStatus.Failed;

        var picked = new MobPatrolPickedEvent(target);
        EntManager.EventBus.RaiseLocalEvent(owner, ref picked);
        if (picked.Cancelled)
            return HTNOperatorStatus.Failed;

        StartPatrol(owner, blackboard);
        return HTNOperatorStatus.Finished;
    }

    private async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanPatrol(EntityUid owner,
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        if (!EntManager.TryGetComponent<MobPatrolComponent>(owner, out var patrol))
            return (false, null);

        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var own = TransformSystem.GetMapCoordinates(owner, xform);
        if (!Ai.IsInsideLeash(owner, xform.GridUid, own))
            return await GoHome(owner, blackboard, cancelToken);

        var now = _timing.CurTime;
        var flags = Pathfinding.GetFlags(blackboard);
        var record = _patrol.Get(owner);
        PathResultEvent? bestPath = null;
        EntityCoordinates bestTarget = default;
        var bestAge = -1d;
        var bestDistance = -1f;
        var bestOther = false;
        var hasLast = blackboard.TryGetValue<bool>(RoofedKey, out var lastRoofed, EntManager);
        var biased = _memory.TryGetPatrolBias(owner, out var contact, out var biasRange, out var bias);

        for (var i = 0; i < Samples; i++)
        {
            Ai.Tally(NumobStat.Paths);
            var path = await Pathfinding.GetRandomPath(owner, 0f, cancelToken, Limit, flags);
            if (cancelToken.IsCancellationRequested)
                return (false, null);
            if (path.Result != PathResult.Path || path.Path.Count == 0)
                continue;

            var end = path.Path.Last().Coordinates;
            if (!Tactics.Safe(owner, path, end))
                continue;

            var endMap = TransformSystem.ToMapCoordinates(end);
            if (!Ai.IsInsideLeash(owner, TransformSystem.GetGrid(end), endMap) || !TryGetArea(patrol, end, out var area))
                continue;

            var age = record.Visited.TryGetValue((patrol.AreaSize, area), out var visited)
                ? (now - visited).TotalSeconds
                : NeverWalked;
            if (TransformSystem.GetGrid(end) is { } endGrid && _patrol.Matters(record, endGrid, patrol.AreaSize, area))
                age *= 2;

            if (biased && contact.MapId == endMap.MapId && (contact.Position - endMap.Position).Length() <= biasRange)
                age *= bias;

            var other = hasLast
                && TransformSystem.GetGrid(end) is { } roofGrid
                && _patrol.Roofed(record, roofGrid, patrol.AreaSize, area) != lastRoofed;
            var distance = (endMap.Position - own.Position).Length();
            if (other != bestOther ? bestOther : age < bestAge || age.Equals(bestAge) && distance <= bestDistance)
                continue;

            bestOther = other;
            bestAge = age;
            bestDistance = distance;
            bestPath = path;
            bestTarget = end;
        }

        return Result(bestPath, bestTarget);
    }

    private bool TryGetArea(MobPatrolComponent patrol, EntityCoordinates coordinates, out Vector2i area)
    {
        area = default;
        if (TransformSystem.GetGrid(coordinates) is not { } gridUid
            || !EntManager.TryGetComponent<MapGridComponent>(gridUid, out var grid))
            return false;

        var tile = _map.LocalToTile(gridUid, grid, coordinates);
        var size = (float) Math.Max(1, patrol.AreaSize);
        area = new Vector2i((int) MathF.Floor(tile.X / size), (int) MathF.Floor(tile.Y / size));
        return true;
    }

    private void StartPatrol(EntityUid owner, NPCBlackboard blackboard)
    {
        if (!EntManager.TryGetComponent<MobPatrolComponent>(owner, out var patrol)
            || !blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, EntManager)
            || !TryGetArea(patrol, target, out var area))
            return;

        var now = _timing.CurTime;
        var walked = _patrol.Get(owner).Visited;
        var age = walked.TryGetValue((patrol.AreaSize, area), out var visited)
            ? (float) (now - visited).TotalSeconds
            : -1f;
        if (TryGetArea(patrol, EntManager.GetComponent<TransformComponent>(owner).Coordinates, out var current))
            walked[(patrol.AreaSize, current)] = now;

        walked[(patrol.AreaSize, area)] = now;
        if (TransformSystem.GetGrid(target) is { } grid)
            blackboard.SetValue(RoofedKey, _patrol.Roofed(_patrol.Get(owner), grid, patrol.AreaSize, area));

        while (walked.Count > Math.Max(1, patrol.MaxAreas))
        {
            walked.Remove(walked.MinBy(static pair => pair.Value).Key);
        }

        Ai.Log(owner, MobDecisionKind.Patrol, TransformSystem.ToMapCoordinates(target), age);
    }
}

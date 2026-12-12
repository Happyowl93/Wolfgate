using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._WG.Numob;

/// <summary>Point picking shared by numob's tactical operators: safe paths, the walk home and patrol areas.</summary>
public sealed partial class MobTacticsSystem : EntitySystem
{
    [Dependency] private MobHazardSystem _hazard = default!;
    [Dependency] private MobWindowCareSystem _windowCare = default!;
    [Dependency] private PathfindingSystem _pathfinding = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        // After the HTN has taken or dropped this tick's finished plans, so a search's failure effects see which.
        UpdatesAfter.Add(typeof(NPCSystem));
    }

    /// <summary>Wakes cover searches waiting for ray budget, and applies failure effects of plans that started.</summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        WakeSearches();
        ResolveFailEffects();
    }

    /// <summary>Whether the point and path avoid new hazards and smashing a venting window.</summary>
    public bool Safe(EntityUid owner, PathResultEvent path, EntityCoordinates target)
    {
        if (_windowCare.PathBreaksVentingWindow(owner, path))
            return false;

        return !TryComp<MobHazardComponent>(owner, out var hazard)
            || !_hazard.IsHazard((owner, hazard), target) && !ReentersHazard((owner, hazard), path);
    }

    /// <summary>Whether the path steps back onto a hazard after leaving the one it starts in.</summary>
    public bool ReentersHazard(Entity<MobHazardComponent> mob, PathResultEvent path)
    {
        var left = false;
        foreach (var node in path.Path)
        {
            var hazard = _hazard.IsHazard((mob, mob.Comp), node.Coordinates);
            if (!hazard)
                left = true;
            else if (left)
                return true;
        }

        return false;
    }

    /// <summary>A safe path to the mob's leash home, or null.</summary>
    public async Task<PathResultEvent?> PathHome(EntityUid owner, NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!TryComp<MobLeashComponent>(owner, out var leash))
            return null;

        var path = await _pathfinding.GetPath(owner, Transform(owner).Coordinates, leash.Home, 1.5f, cancelToken,
            _pathfinding.GetFlags(blackboard));
        return path.Result == PathResult.Path && Safe(owner, path, leash.Home) ? path : null;
    }

    /// <summary>Gets the patrol area that holds the coordinates, in blocks of the patrol's area size.</summary>
    public bool TryGetArea(MobPatrolComponent patrol, EntityCoordinates coordinates, out Vector2i area)
    {
        area = default;
        if (_transform.GetGrid(coordinates) is not { } gridUid
            || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var tile = _map.LocalToTile(gridUid, grid, coordinates);
        var size = (float) Math.Max(1, patrol.AreaSize);
        area = new Vector2i((int) MathF.Floor(tile.X / size), (int) MathF.Floor(tile.Y / size));
        return true;
    }
}

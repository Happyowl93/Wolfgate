using Content.Server._WG.Numob;
using Robust.Shared.Map.Components;

namespace Content.Server.NPC.Pathfinding;

/// <summary>Marks tiles with an anchored hazard, so paths that ask to avoid hazards go round them.</summary>
public sealed partial class PathfindingSystem
{
    [Dependency] private MobHazardSystem _wgHazard = default!;

    /// <summary>Blackboard key that makes an NPC's paths avoid hazard tiles.</summary>
    public const string WgAvoidHazardsKey = "NavAvoidHazards";

    /// <summary>Extra cost per hazard tile crossed, so a route a few tiles longer wins.</summary>
    private const float WgHazardCost = 20f;

    private bool WgHazardTile(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchored = _maps.GetAnchoredEntitiesEnumerator(grid, grid.Comp, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (_wgHazard.IsHazardEntity(uid.Value))
                return true;
        }

        return false;
    }
}

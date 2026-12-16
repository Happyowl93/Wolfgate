using System.Numerics;
using Content.Server._WG.Planets;
using Content.Server._WG.Planets.Bounds;
using Robust.Shared.Map;
using Content.Server.Shuttles.Components;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._WG.Planets;
using Content.Shared.Gravity;
using Content.Shared.Parallax.Biomes;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Utility;

namespace Content.Server._WG.Liquids;

public sealed partial class WGOceanSystem
{
    [Dependency] private WGPlanetFaunaSystem _fauna = default!;
    [Dependency] private MapLoaderSystem _loader = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private MetaDataSystem _meta = default!;

    private void OnPreloaded(ref WGPlanetPreloadedEvent args)
    {
        if (TryComp<WGOceanLayerComponent>(args.Ground, out var sea) && !sea.Submerged &&
            TryComp<WGPlanetBoundsComponent>(args.Ground, out var bounds))
            PlaceSites(args.Ground, bounds.Centre, bounds.Radius);
    }

    /// <summary>Probe a few footprints near the centre. Isolated sites need no road planner or ocean mask.</summary>
    public void PlaceSites(EntityUid uid, Vector2 centre, float radius)
    {
        var sea = Comp<WGOceanLayerComponent>(uid);
        if (sea.Submerged || sea.Sites.Count != 0)
            return;
        var grid = Comp<MapGridComponent>(uid);
        var origin = centre.Floored();
        var nearby = new List<Entity<MapGridComponent>>();
        Vector2i? harbour = null;
        Vector2i? island = null;
        for (var r = 0; r < radius - 13f && (harbour == null || island == null); r += 4)
        for (var x = -r; x <= r; x += 4)
        for (var y = -r; y <= r; y += 4)
        {
            if (Math.Abs(x) != r && Math.Abs(y) != r)
                continue;
            var at = origin + new Vector2i(x, y);
            if (harbour == null && Clear(at, 13, 6, true))
                harbour = at;
            if (island == null && Vector2.Distance(centre, at) >= sea.LandingRadius + 5f && Clear(at, 3, 3, false))
                island = at;
        }

        if (island is { } land)
            Place("shelter", land);
        if (harbour is not { } dock)
        {
            Log.Warning($"No deep harbour near {centre} on {ToPrettyString(uid)}");
            return;
        }
        Log.Info($"Neris harbour {dock}, island shelter {island}");
        Place("pontoon", dock);
        Place("skiff", dock + new Vector2i(-8, 0), mobile: true);
        Place("bathyscaphe", dock + new Vector2i(8, 0), mobile: true);
        var below = sea.Other;
        _biome.WgLoadStairsLanding((below, Comp<BiomeComponent>(below), Comp<MapGridComponent>(below)), dock);
        Place("wreck", dock, under: true);

        // A handful of feeding grounds. The planet population manager owns encounters and retirement.
        for (var n = 0; n < 8; n++)
        {
            var angle = n * MathF.Tau / 8f;
            var spot = (Vector2) dock + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 30f;
            if (Vector2.Distance(spot, centre) < radius - 4f)
                _fauna.AddEncounter(new EntityCoordinates(below, spot), "WGNerisFish");
        }

        bool Clear(Vector2i at, int width, int height, bool wet)
        {
            if (!Fits(at))
                return false;
            for (var dx = -width; dx <= width; dx++)
            for (var dy = -height; dy <= height; dy++)
            {
                if (!Fits(at + new Vector2i(dx, dy)))
                    return false;
            }
            nearby.Clear();
            _map.FindGridsIntersecting(Transform(uid).MapID, Box2.CenteredAround(at, new Vector2(width * 2 + 2, height * 2 + 2)),
                ref nearby, approx: true, includeMap: false);
            return nearby.Count == 0;

            bool Fits(Vector2i cell)
            {
                if (!_map.TryGetTile(grid, cell, out var tile) || tile.IsEmpty)
                    return false;
                var depth = _turf.GetContentTileDefinition(tile).WGLiquidDepth;
                return wet ? depth >= 1 : depth == 0;
            }
        }

        void Place(string name, Vector2i at, bool mobile = false, bool under = false)
        {
            var path = new ResPath($"/{(mobile ? "SharedMaps" : "Maps")}/_WG/Liquids/{name}.yml");
            if (!_loader.TryLoadGrid(Transform(under ? sea.Other : uid).MapID, path, out var loaded, offset: at))
                return;

            var hull = loaded.Value.Owner;
            sea.Sites[name] = hull;
            _meta.SetEntityName(hull, Loc.GetString($"wg-liquids-{name}"));
            var gravity = EnsureComp<GravityComponent>(hull);
            gravity.Enabled = true;
            gravity.Inherent = true;
            Dirty(hull, gravity);

            if (!mobile)
            {
                if (under)
                    _flood.Wake(hull);
                RemComp<ShuttleComponent>(hull);
                EnsureComp<CEZMappingAnchorGridComponent>(hull);
                _physics.SetBodyType(hull, BodyType.Static);
                return;
            }

            EnsureComp<Content.Shared._WG.Liquids.WGMarineWakeComponent>(hull);
            var craft = EnsureComp<WGMarineCraftComponent>(hull);
            craft.Submersible = name == "bathyscaphe";
            var children = Transform(hull).ChildEnumerator;
            while (children.MoveNext(out var child))
            {
                if (MetaData(child).EntityPrototype?.ID != "ChairPilotSeat")
                    continue;
                craft.Seat = child;
                EnsureComp<WGMarineHelmComponent>(child);
                break;
            }
        }
    }
}

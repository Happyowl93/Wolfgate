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
    [Dependency] private ITileDefinitionManager _siteTiles = default!;
    [Dependency] private WGFloodSystem _flood = default!;
    [Dependency] private WGPlanetFaunaSystem _fauna = default!;
    [Dependency] private MapLoaderSystem _loader = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private MetaDataSystem _meta = default!;

    /// <summary>Load only the selected encounter chunk and honour later terrain edits.</summary>
    private bool PrepareHabitat(EntityCoordinates spot)
    {
        if (!TryComp<BiomeComponent>(spot.EntityId, out var biome) ||
            !TryComp<MapGridComponent>(spot.EntityId, out var grid))
            return false;
        var cell = spot.Position.Floored();
        if (!_map.TryGetTile(grid, cell, out var tile) || tile.IsEmpty)
        {
            _biome.WgLoadSeabedTile((spot.EntityId, biome, grid), cell);
            if (!_map.TryGetTile(grid, cell, out tile) || tile.IsEmpty)
                return false;
        }
        var def = _turf.GetContentTileDefinition(tile);
        return def.WGBedDepth >= 0.8f || def.WGSeabedTile != null && def.WGLiquidDepth >= 0.8f;
    }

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
        // The coastal strip lies outside the guaranteed landing circle. Keep the standard power and repair chain.
        if (sea.LandingRadius > 0)
        {
            foreach (var dir in new[] { Vector2i.Right, Vector2i.Left, Vector2i.Up, Vector2i.Down })
            {
                var pad = origin + dir * ((int) sea.LandingRadius + 4);
                if (!Clear(pad, 3, 2, false))
                    continue;
                PlaceRelay(pad);
                break;
            }
        }

        if (harbour is not { } dock)
        {
            Log.Warning($"No deep harbour near {centre} on {ToPrettyString(uid)}");
            return;
        }
        Log.Info($"Neris harbour {dock}, island shelter {island}");
        Place("pontoon", dock);
        var below = sea.Other;
        var wreck = dock + new Vector2i(8, 0);
        _biome.WgLoadStairsLanding((below, Comp<BiomeComponent>(below), Comp<MapGridComponent>(below)), wreck);
        Place("wreck", wreck, under: true);
        var habitat = dock - new Vector2i(8, 0);
        _biome.WgLoadStairsLanding((below, Comp<BiomeComponent>(below), Comp<MapGridComponent>(below)), habitat);
        Place("habitat", habitat, under: true);

        // Encounter records cost no entities until a visitor arrives. The outer ring includes predators.
        Func<EntityCoordinates, bool> prepare = PrepareHabitat;
        for (var n = 0; n < 48; n++)
        {
            var angle = n * 2.399963f;
            var spot = (Vector2) dock + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (14f + n * 2.8f);
            if (Vector2.Distance(spot, centre) < radius - 4f &&
                _map.TryGetTile(grid, spot.Floored(), out var water) && !water.IsEmpty &&
                _turf.GetContentTileDefinition(water) is { WGSeabedTile: not null, WGLiquidDepth: >= 0.8f } bed)
            {
                var table = n > 12 && bed.WGLiquidDepth >= 8f ? "WGNerisTrench" : "WGNerisFish";
                _fauna.AddEncounter(new EntityCoordinates(below, spot), table, prepare);
                if (n % 4 == 0)
                    _fauna.AddEncounter(new EntityCoordinates(uid, spot), "WGNerisShoal", prepare);
            }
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

        void PlaceRelay(Vector2i at)
        {
            var relay = _map.CreateGridEntity(Transform(uid).MapID);
            _transform.SetLocalPosition(relay.Owner, at);
            var tile = new Tile(_siteTiles["FloorSteel"].TileId);
            for (var x = -3; x <= 2; x++)
            for (var y = -2; y <= 1; y++)
                _map.SetTile(relay, new Vector2i(x, y), tile);
            var gravity = EnsureComp<GravityComponent>(relay);
            gravity.Enabled = gravity.Inherent = true;
            Dirty(relay, gravity);
            EnsureComp<CEZMappingAnchorGridComponent>(relay);
            _physics.SetBodyType(relay, BodyType.Static);
            _meta.SetEntityName(relay, Loc.GetString("wg-neris-relay"));
            sea.Sites["relay"] = relay;

            void Fit(string id, int x, int y) =>
                SpawnAtPosition(id, _map.GridTileToLocal(relay, relay.Comp, new Vector2i(x, y)));
            for (var x = 0; x <= 2; x++)
                Fit("CableHV", x, -1);
            Fit("CableHV", 2, 0);
            Fit("CableMV", 2, 0);
            Fit("CableMV", 1, 0);
            for (var x = -2; x <= 1; x++)
                Fit("CableApcExtension", x, 0);
            Fit("GeneratorRTG", 0, -1);
            Fit("GeneratorRTG", 2, -1);
            Fit("SubstationWallBasic", 2, 0);
            Fit("APCBasic", 1, 0);
            Fit("WGMassTransceiver", -2, 0);
        }

        void Place(string name, Vector2i at, bool under = false)
        {
            var path = new ResPath($"/Maps/_WG/Liquids/{name}.yml");
            if (!_loader.TryLoadGrid(Transform(under ? sea.Other : uid).MapID, path, out var loaded, offset: at))
                return;

            var hull = loaded.Value.Owner;
            sea.Sites[name] = hull;
            _meta.SetEntityName(hull, Loc.GetString($"wg-liquids-{name}"));
            var gravity = EnsureComp<GravityComponent>(hull);
            gravity.Enabled = true;
            gravity.Inherent = true;
            Dirty(hull, gravity);

            if (under)
                _flood.Wake(hull);
            if (name == "pontoon")
            {
                SpawnAttachedTo("WGLiftBag", new EntityCoordinates(hull, new Vector2(-0.5f, 1.5f)));
                SpawnAttachedTo("WGLifeJacket", new EntityCoordinates(hull, new Vector2(0.5f, 2.5f)));
                SpawnAttachedTo("ClothingShoesFlippers", new EntityCoordinates(hull, new Vector2(1.5f, 1.5f)));
            }
            RemComp<ShuttleComponent>(hull);
            EnsureComp<CEZMappingAnchorGridComponent>(hull);
            _physics.SetBodyType(hull, BodyType.Static);
        }
    }
}

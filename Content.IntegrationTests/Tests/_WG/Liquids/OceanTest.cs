#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Tests._WG.Planets;
using Content.Server._WG.Liquids;
using Content.Server._WG.Planets;
using Content.Server.Body.Systems;
using Content.Server.Parallax;
using Content.Shared._WG.Liquids;
using Content.Shared._WG.Planets;
using Content.Shared._WG.PixelShift;
using Content.Shared.Atmos;
using Content.Shared.Actions;
using Robust.Shared.Timing;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Maps;
using Content.Shared.Gravity;
using Content.Shared.Throwing;
using Content.Shared.Buckle;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Physics.Components;
using Content.Shared.Parallax.Biomes;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._WG.Liquids;

/// <summary>Surface generation, diving and the return trip on a real planet stack.</summary>
[TestFixture]
[TestOf(typeof(WGOceanSystem))]
public sealed class OceanTest
{
    private static readonly ProtoId<BiomeTemplatePrototype> Islands = "WGArchipelago";
    private static readonly ProtoId<WGPlanetSurfacePrototype> Neris = "WGSurfaceNeris";

    [TestCase(20260913)]
    [TestCase(314159)]
    [TestCase(271828)]
    public async Task IslandAccess(int seed)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();
        var uid = testMap.MapUid;
        var biomes = server.System<BiomeSystem>();
        await server.WaitAssertion(() =>
        {
            var proto = server.ResolveDependency<IPrototypeManager>().Index(Islands);
            biomes.EnsurePlanet(uid, proto, seed);
            var biome = server.EntMan.GetComponent<BiomeComponent>(uid);
            var dry = 0;
            var beach = false;
            var turf = server.System<TurfSystem>();
            for (var x = -128; x < 128; x += 2)
            for (var y = -128; y < 128; y += 2)
            {
                var cell = new Vector2i(x, y);
                if (biomes.WgIsWater((uid, biome), cell))
                    continue;
                dry++;
                if (!biomes.WgIsWater((uid, biome), cell + Vector2i.Right))
                    continue;

                beach = true;
                biomes.TryGetBiomeTile(cell, biome.Layers, biome.Seed, (Entity<MapGridComponent>?) null, out var sand);
                Assert.That(turf.GetContentTileDefinition(sand!.Value).ID, Is.EqualTo("WGBeachSand"), $"Coast at {cell}");
            }
            Assert.That(dry, Is.InRange(50, 5000));
            Assert.That(beach, Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(0.6f)]
    [TestCase(1f)]
    [TestCase(1.4f)]
    public void WaterlineTracksHeight(float height)
    {
        Assert.That(WGSwimming.Waterline(0.25f, height, 1f), Is.EqualTo(0.14f).Within(0.001f));
        Assert.That(WGSwimming.Waterline(3f, height, 1f), Is.EqualTo(0.54f * height).Within(0.001f));
        Assert.That(WGSwimming.Waterline(8f, height, 0.15f), Is.InRange(0.65f * height, 0.75f * height));
        Assert.That(WGSwimming.Waterline(3f, height, 0f), Is.GreaterThan(height));
    }

    [Test]
    public async Task ExhaustionStopsSurfaceBreathing()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var scene = await pair.CreateTestMap();
        var maps = server.System<SharedMapSystem>();
        var tiles = server.ResolveDependency<ITileDefinitionManager>();
        var grid = scene.Grid;
        EntityUid swimmer = default;
        await server.WaitAssertion(() =>
        {
            var air = GroundCover.GroundCoverTest.Air(Atmospherics.T20C);
            server.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().SetMapAtmosphere(scene.MapUid, false, air);
            var patch = new List<(Vector2i, Tile)>();
            for (var x = -20; x <= 20; x++)
            for (var y = -4; y <= 4; y++)
                patch.Add((new Vector2i(x, y), new Tile(tiles["WGSea"].TileId)));
            maps.SetTiles(grid, grid.Comp, patch);
            var gravity = em.EnsureComponent<GravityComponent>(grid);
            gravity.Enabled = gravity.Inherent = true;
            em.Dirty(grid, gravity);
            swimmer = em.SpawnAttachedTo("MobHuman", maps.GridTileToLocal(grid, grid.Comp, Vector2i.Zero));
            var normal = new InhaleLocationEvent();
            em.EventBus.RaiseLocalEvent(swimmer, ref normal);
            Assert.That(normal.Gas, Is.Null);
        });
        await server.WaitRunTicks(pair.SecondsToTicks(2.5f));
        await server.WaitAssertion(() =>
        {
            var stamina = em.GetComponent<StaminaComponent>(swimmer);
            Assert.That(stamina.StaminaDamage, Is.Positive);
            Assert.That(em.GetComponent<DamageableComponent>(swimmer).Damage.DamageDict.GetValueOrDefault("Asphyxiation").Float(), Is.Zero);
            stamina.StaminaDamage = stamina.CritThreshold - 1f;
        });
        await server.WaitRunTicks(pair.SecondsToTicks(15));
        await server.WaitAssertion(() =>
        {
            // Cosmetic offsets must not move the breathing point to the neighbouring tile.
            var shift = em.EnsureComponent<WGPixelShiftComponent>(swimmer);
            shift.Offset = new Vector2i(16, 16);
            shift.Tilt = 30;
            em.Dirty(swimmer, shift);
            var tired = new InhaleLocationEvent();
            em.EventBus.RaiseLocalEvent(swimmer, ref tired);
            Assert.That(tired.Gas?.GetMoles(Gas.WaterVapor), Is.Positive);
            Assert.That(em.GetComponent<DamageableComponent>(swimmer).Damage.DamageDict.GetValueOrDefault("Asphyxiation").Float(), Is.Positive);
            var at = em.GetComponent<TransformComponent>(swimmer).LocalPosition.Floored();
            maps.SetTile(grid, at, new Tile(tiles["WGSeaShallows"].TileId));
            shift.Offset = new Vector2i(-16, -16);
            em.Dirty(swimmer, shift);
            var safe = new InhaleLocationEvent();
            em.EventBus.RaiseLocalEvent(swimmer, ref safe);
            Assert.That(safe.Gas, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LooseObjectsSinkOnContact()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var biomes = server.System<BiomeSystem>();
        var maps = server.System<SharedMapSystem>();
        var layers = new List<EntityUid>();
        var at = new Vector2i(64, 64);
        EntityUid ground = default, below = default, thrown = default, loose = default, floating = default;
        EntityUid supported = default, wading = default, bridge = default;
        TransformComponent Position(EntityUid uid) => em.GetComponent<TransformComponent>(uid);

        await PlanetFixture.EnableFeature(pair);
        try
        {
            await server.WaitAssertion(() =>
            {
                var proto = server.ResolveDependency<IPrototypeManager>().Index(Neris);
                var built = server.System<WGPlanetNetworkSystem>().BuildNetwork(proto, Vector2.Zero, "Neris", null);
                var network = em.GetComponent<WGPlanetNetworkComponent>(built!.Value);
                layers.AddRange(network.Layers);
                ground = layers[0];
                below = network.LowerLayers[0];
                var grid = em.GetComponent<MapGridComponent>(ground);
                var biome = em.GetComponent<BiomeComponent>(ground);
                biomes.WgLoadStairsLanding((ground, biome, grid), at);
                var tiles = server.ResolveDependency<ITileDefinitionManager>();
                EntityCoordinates Point(int x, int y) => maps.GridTileToLocal(ground, grid, at + new Vector2i(x, y));
                for (var x = -2; x <= 6; x++)
                for (var y = -2; y <= 2; y++)
                    maps.SetTile((ground, grid), at + new Vector2i(x, y), new Tile(tiles["WGSea"].TileId));
                maps.SetTile((ground, grid), at + new Vector2i(-2, 0), new Tile(tiles["WGSeaShallows"].TileId));

                thrown = em.SpawnAttachedTo("Crowbar", Point(0, 0));
                server.System<ThrowingSystem>().TryThrow(thrown, new Vector2(4, 0), 5f);
                loose = em.SpawnAttachedTo("Bucket", Point(0, 2));
                floating = em.SpawnAttachedTo("Crowbar", Point(0, -2));
                em.EnsureComponent<WGBuoyantComponent>(floating);
                bridge = em.SpawnAttachedTo("Catwalk", Point(2, 2));
                supported = em.SpawnAttachedTo("Crowbar", Point(2, 2));
                wading = em.SpawnAttachedTo("Crowbar", Point(-2, 0));
            });
            await server.WaitRunTicks(pair.SecondsToTicks(0.3f));
            await server.WaitAssertion(() =>
            {
                Assert.That(em.HasComponent<ThrownItemComponent>(thrown), Is.True);
                Assert.That(Position(thrown).MapUid, Is.EqualTo(ground));
                Assert.That(Position(loose).MapUid, Is.EqualTo(below));
                Assert.That(Position(loose).LocalPosition.Floored(), Is.EqualTo(at + new Vector2i(0, 2)));
                Assert.That(Position(wading).MapUid, Is.EqualTo(ground));
                server.System<SharedTransformSystem>().SetCoordinates(wading,
                    maps.GridTileToLocal(ground, em.GetComponent<MapGridComponent>(ground), at));
            });
            await server.WaitRunTicks(pair.SecondsToTicks(1f));
            await server.WaitAssertion(() =>
            {
                Assert.That(em.HasComponent<ThrownItemComponent>(thrown), Is.False);
                Assert.That(Position(thrown).MapUid, Is.EqualTo(below));
                Assert.That(Position(thrown).LocalPosition.X, Is.GreaterThan(at.X + 2));
                Assert.That(Position(wading).MapUid, Is.EqualTo(below));
                Assert.That(Position(floating).MapUid, Is.EqualTo(ground));
                Assert.That(Position(supported).MapUid, Is.EqualTo(ground));
                em.DeleteEntity(bridge);
                em.RemoveComponent<WGBuoyantComponent>(floating);
            });
            await server.WaitRunTicks(3);
            await server.WaitAssertion(() =>
            {
                Assert.That(Position(supported).MapUid, Is.EqualTo(below));
                Assert.That(Position(floating).MapUid, Is.EqualTo(below));
            });
        }
        finally
        {
            if (layers.Count > 0)
                await PlanetFixture.Teardown(pair, layers);
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RoundTrip()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var biomes = server.System<BiomeSystem>();
        var levels = server.System<WGOceanSystem>();
        var maps = server.System<SharedMapSystem>();
        var layers = new List<EntityUid>();
        await PlanetFixture.EnableFeature(pair);
        try
        {
            await server.WaitAssertion(() =>
            {
                var proto = server.ResolveDependency<IPrototypeManager>().Index(Neris);
                var built = server.System<WGPlanetNetworkSystem>().BuildNetwork(proto, Vector2.Zero, "Neris", null);
                Assert.That(built, Is.Not.Null);
                var network = em.GetComponent<WGPlanetNetworkComponent>(built!.Value);
                layers.AddRange(network.Layers);
                Assert.That(network.LowerLayers.Count, Is.EqualTo(1));
                var ground = layers[0];
                var below = network.LowerLayers[0];
                var atmos = server.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>();
                var seabed = atmos.GetTileMixture(null, below, Vector2i.Zero)!;
                Assert.That(seabed.Pressure, Is.InRange(175f, 185f));
                Assert.That(seabed.GetMoles(Gas.Oxygen), Is.Zero);
                var grid = em.GetComponent<MapGridComponent>(ground);
                var biome = em.GetComponent<BiomeComponent>(ground);
                biomes.WgLoadStairsLanding((ground, biome, grid), Vector2i.Zero);
                var water = server.System<WGLiquidSystem>();
                var lower = em.GetComponent<BiomeComponent>(below);
                var turf = server.System<TurfSystem>();
                // Repaint an existing tile before the corresponding seabed chunk streams in.
                var bedGrid = em.GetComponent<MapGridComponent>(below);
                var tiles = server.ResolveDependency<ITileDefinitionManager>();
                var brush = new Vector2i(1, 1);
                maps.SetTile(ground, grid, brush, new Tile(tiles["WGSeaReef"].TileId, variant: 5));
                biomes.WgLoadSeabedTile((below, lower, bedGrid), brush);
                Tile Bottom() => maps.GetTileRef(below, bedGrid, brush).Tile;
                Assert.That(Bottom(), Is.EqualTo(new Tile(tiles["WGReefBed"].TileId, variant: 5)));
                maps.SetTile(ground, grid, brush, new Tile(tiles["WGSeaTrench"].TileId));
                Assert.That(Bottom().TypeId, Is.EqualTo(tiles["WGTrenchBed"].TileId));
                maps.SetTile(ground, grid, brush, new Tile(tiles["WGBeachSand"].TileId));
                Assert.That(Bottom().TypeId, Is.EqualTo(tiles["WGIslandBase"].TileId));
                maps.SetTile(below, bedGrid, brush, new Tile(tiles["FloorSteel"].TileId));
                maps.SetTile(ground, grid, brush, new Tile(tiles["WGSea"].TileId));
                Assert.That(Bottom().TypeId, Is.EqualTo(tiles["FloorSteel"].TileId));

                var radar = em.GetComponent<WGOrbitLayerComponent>(layers[^1]);
                biomes.TryGetBiomeTile(Vector2i.Zero, radar.RadarLayers, radar.RadarSeed,
                    (Entity<MapGridComponent>?) null, out var centre);
                Assert.That(turf.GetContentTileDefinition(centre!.Value).WGLiquidDepth, Is.Zero);
                // The shoreline meanders. Walk out from the landing pad to the last dry tile.
                foreach (var direction in new[] { Vector2i.Up, Vector2i.Right, Vector2i.Down, Vector2i.Left })
                {
                    var distance = 31;
                    while (distance < 45 && !biomes.WgIsWater((ground, biome), direction * distance))
                        distance++;
                    Assert.That(distance, Is.LessThan(45));
                    biomes.TryGetBiomeTile(direction * (distance - 1), biome.Layers, biome.Seed,
                        (Entity<MapGridComponent>?) null, out var shore);
                    Assert.That(turf.GetContentTileDefinition(shore!.Value).ID, Is.EqualTo("WGBeachSand"));
                }
                var depths = new HashSet<float>();
                var diveAt = Vector2i.Zero;
                for (var x = -96; x <= 96; x += 2)
                for (var y = -96; y <= 96; y += 2)
                {
                    var at = new Vector2i(x, y);
                    biomes.TryGetBiomeTile(at, biome.Layers, biome.Seed, (Entity<MapGridComponent>?) null, out var surface);
                    biomes.TryGetBiomeTile(at, lower.Layers, lower.Seed, (Entity<MapGridComponent>?) null, out var bottom);
                    var depth = turf.GetContentTileDefinition(surface!.Value).WGLiquidDepth;
                    if (x * x + y * y <= 31 * 31)
                        Assert.That(depth, Is.Zero, $"Wet landing at {at}");
                    if (depth <= 0f)
                        continue;
                    depths.Add(depth);
                    Assert.That(turf.GetContentTileDefinition(bottom!.Value).WGBedDepth, Is.EqualTo(depth), $"Depth mismatch at {at}");
                    Assert.That(bottom.Value.Variant, Is.EqualTo(surface.Value.Variant));
                    if (depth > 1f && diveAt == Vector2i.Zero)
                        diveAt = at;
                }
                Assert.That(depths, Is.EquivalentTo(new[] { 0.25f, 0.85f, 3f, 8f }));
                Assert.That(biomes.WgIsWater((ground, biome), Vector2i.Zero), Is.False);
                biomes.WgLoadStairsLanding((ground, biome, grid), diveAt);
                Assert.That(biomes.WgIsWater((ground, biome), diveAt), Is.True);
                var diver = em.SpawnAttachedTo("MobHuman", maps.GridTileToLocal(ground, grid, diveAt));
                var bridge = em.SpawnAttachedTo("Catwalk", maps.GridTileToLocal(ground, grid, diveAt));
                Assert.That(water.Contact(diver).Depth, Is.Zero);
                Assert.That(levels.TryCross(diver, false), Is.False);
                server.PlayerMan.SetAttachedEntity(pair.Player!, diver);
                levels.Update(0f);
                Assert.That(em.HasComponent<WGSwimmerActionComponent>(diver), Is.False);
                em.DeleteEntity(bridge);
                water.Refresh(diver);
                water.Update(0f);
                levels.Update(0f);
                var action = em.GetComponent<WGSwimmerActionComponent>(diver).Action!.Value;
                var swim = em.GetComponent<InstantActionComponent>(action);
                var actions = server.System<SharedActionsSystem>();
                var timing = server.ResolveDependency<IGameTiming>();
                Assert.That(swim.AttachedEntity, Is.EqualTo(diver));
                Assert.That(swim.Toggled, Is.False);
                actions.PerformAction(diver, null, action, swim, swim.BaseEvent, timing.CurTime, false);
                Assert.That(swim.Toggled, Is.True);
                Assert.That(em.GetComponent<TransformComponent>(diver).MapUid, Is.EqualTo(below));
                var breath = new InhaleLocationEvent();
                em.EventBus.RaiseLocalEvent(diver, ref breath);
                Assert.That(breath.Gas?.GetMoles(Gas.WaterVapor), Is.Positive);
                Assert.That(breath.Gas?.GetMoles(Gas.Oxygen), Is.Zero);
                var supplied = new GasMixture(0.5f);
                var gear = new InhaleLocationEvent(supplied);
                em.EventBus.RaiseLocalEvent(diver, ref gear);
                Assert.That(gear.Gas, Is.SameAs(supplied));
                actions.PerformAction(diver, null, action, swim, swim.BaseEvent, timing.CurTime, false);
                Assert.That(swim.Toggled, Is.False);
                Assert.That(em.GetComponent<TransformComponent>(diver).MapUid, Is.EqualTo(ground));
                var transform = server.System<SharedTransformSystem>();
                transform.SetCoordinates(diver, maps.GridTileToLocal(ground, grid, Vector2i.Zero));
                water.Refresh(diver);
                water.Update(0f);
                levels.Update(0f);
                Assert.That(swim.AttachedEntity, Is.Null);
                transform.SetCoordinates(diver, maps.GridTileToLocal(ground, grid, diveAt));
                water.Update(0f);
                levels.Update(0f);
                Assert.That(swim.AttachedEntity, Is.EqualTo(diver));
                Assert.That(em.GetComponent<WGSwimmerActionComponent>(diver).Action, Is.EqualTo(action));
                server.PlayerMan.SetAttachedEntity(pair.Player!, null);
                em.DeleteEntity(diver);

                for (var x = -64; x <= 64; x += 8)
                for (var y = -64; y <= 64; y += 8)
                    biomes.WgLoadStairsLanding((ground, biome, grid), new Vector2i(x, y));
                levels.PlaceSites(ground, Vector2.Zero, 80);
                var sites = em.GetComponent<WGOceanLayerComponent>(ground).Sites;
                Assert.That(sites.ContainsKey("shelter"), Is.True);
                Assert.That(sites.ContainsKey("pontoon"), Is.True);
                Assert.That(sites.ContainsKey("wreck"), Is.True);
                var skiff = sites["skiff"];
                Assert.That(levels.ChangeLayer(skiff, false), Is.False);
                var helm = em.GetComponent<WGMarineCraftComponent>(skiff).Seat;
                var pilot = em.SpawnAttachedTo("MobHuman", em.GetComponent<TransformComponent>(helm).Coordinates);
                Assert.That(server.System<SharedBuckleSystem>().TryBuckle(pilot, pilot, helm), Is.True);
                var controls = server.System<SharedMoverController>();
                var mover = em.GetComponent<InputMoverComponent>(pilot);
                controls.SetVelocityDirection((pilot, mover), Direction.North, 0, true);
                levels.Update(0.1f);
                var body = em.GetComponent<PhysicsComponent>(skiff);
                Assert.That(body.LinearVelocity.Y, Is.Positive);

                // Put a sandbar under the bow, then reverse toward clear water.
                var ship = em.GetComponent<MapGridComponent>(skiff);
                var matrix = server.System<SharedTransformSystem>().GetWorldMatrix(skiff);
                var bow = Vector2i.Zero;
                var top = int.MinValue;
                foreach (var piece in maps.GetAllTiles(skiff, ship))
                {
                    if (piece.Tile.IsEmpty || piece.GridIndices.Y <= top)
                        continue;
                    top = piece.GridIndices.Y;
                    var point = Vector2.Transform((Vector2) piece.GridIndices + new Vector2(0.5f), matrix);
                    bow = maps.WorldToTile(ground, grid, point);
                }
                var saved = maps.GetTileRef(ground, grid, bow).Tile;
                maps.SetTile(ground, grid, bow, new Tile(server.ResolveDependency<ITileDefinitionManager>()["FloorAsteroidSand"].TileId));
                levels.Update(0.1f);
                Assert.That(body.LinearVelocity, Is.EqualTo(Vector2.Zero));
                controls.SetVelocityDirection((pilot, mover), Direction.North, 1, false);
                controls.SetVelocityDirection((pilot, mover), Direction.South, 2, true);
                levels.Update(0.1f);
                Assert.That(body.LinearVelocity.Y, Is.Negative);
                controls.SetVelocityDirection((pilot, mover), Direction.South, 3, false);
                maps.SetTile(ground, grid, bow, saved);
                levels.Update(0.1f);
                Assert.That(body.LinearVelocity, Is.EqualTo(Vector2.Zero));
                em.DeleteEntity(pilot);
                var sub = sites["bathyscaphe"];
                Assert.That(levels.SetMoored(sub, true), Is.True);
                Assert.That(levels.ChangeLayer(sub, false), Is.False);
                Assert.That(levels.SetMoored(sub, false), Is.True);
                Assert.That(levels.ChangeLayer(sub, false), Is.True);
                Assert.That(em.GetComponent<TransformComponent>(sub).MapUid, Is.EqualTo(below));
                var flood = server.System<WGFloodSystem>();
                for (var n = 0; n < 16; n++)
                    flood.Step();
                var compartment = new Vector2i(0, 1);
                var outer = new Vector2i(0, -1);
                Assert.That(flood.Pump(sub, compartment, 5000), Is.Null);
                var cabin = em.SpawnAttachedTo("MobHuman", new EntityCoordinates(sub, new Vector2(0.5f, 1.5f)));
                var dry = new InhaleLocationEvent();
                em.EventBus.RaiseLocalEvent(cabin, ref dry);
                Assert.That(dry.Gas?.GetMoles(Gas.WaterVapor) ?? 0, Is.Zero);
                em.DeleteEntity(cabin);
                var hull = em.GetComponent<MapGridComponent>(sub);
                var door = new Vector2i(0, -2);
                var fixtures = maps.GetAnchoredEntities(sub, hull, door);
                Assert.That(fixtures.MoveNext(out var hatch), Is.True);
                em.DeleteEntity(hatch!.Value);
                flood.Wake(sub);
                for (var n = 0; n < 16; n++)
                    flood.Step();
                Assert.That(flood.Pump(sub, compartment, 5000), Is.Null);
                Assert.That(flood.Pump(sub, outer, 250)?.Volume.Float(), Is.EqualTo(250f));
                em.SpawnAttachedTo("MetalDoor", maps.GridTileToLocal(sub, hull, door));
                flood.Wake(sub);
                flood.Step();
                Assert.That(flood.Pump(sub, outer, 5000)?.Volume.Float(), Is.EqualTo(2750f));
                Assert.That(flood.Pump(sub, outer, 1), Is.Null);
                Assert.That(levels.ChangeLayer(sub, true), Is.True);
                Assert.That(em.GetComponent<TransformComponent>(sub).MapUid, Is.EqualTo(ground));
            });
        }
        finally
        {
            if (layers.Count > 0)
                await PlanetFixture.Teardown(pair, layers);
        }
        await pair.CleanReturnAsync();
    }
}

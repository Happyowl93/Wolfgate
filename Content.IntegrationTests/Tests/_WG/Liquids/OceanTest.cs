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
using Content.Shared.Atmos;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Maps;
using Content.Shared.Gravity;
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
            for (var x = -128; x < 128; x += 2)
            for (var y = -128; y < 128; y += 2)
            {
                var cell = new Vector2i(x, y);
                if (biomes.WgIsWater((uid, biome), cell))
                    continue;
                dry++;
                if (!beach && biomes.WgIsWater((uid, biome), cell + Vector2i.Right))
                    beach = true;
            }
            Assert.That(dry, Is.InRange(50, 5000));
            Assert.That(beach, Is.True);
        });
        await pair.CleanReturnAsync();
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
            var tired = new InhaleLocationEvent();
            em.EventBus.RaiseLocalEvent(swimmer, ref tired);
            Assert.That(tired.Gas?.GetMoles(Gas.WaterVapor), Is.Positive);
            Assert.That(em.GetComponent<DamageableComponent>(swimmer).Damage.DamageDict.GetValueOrDefault("Asphyxiation").Float(), Is.Positive);
            var at = em.GetComponent<TransformComponent>(swimmer).LocalPosition.Floored();
            maps.SetTile(grid, at, new Tile(tiles["WGSeaShallows"].TileId));
            var safe = new InhaleLocationEvent();
            em.EventBus.RaiseLocalEvent(swimmer, ref safe);
            Assert.That(safe.Gas, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RoundTrip()
    {
        await using var pair = await PoolManager.GetServerClient();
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
                var radar = em.GetComponent<WGOrbitLayerComponent>(layers[^1]);
                biomes.TryGetBiomeTile(Vector2i.Zero, radar.RadarLayers, radar.RadarSeed,
                    (Entity<MapGridComponent>?) null, out var centre);
                Assert.That(turf.GetContentTileDefinition(centre!.Value).WGLiquidDepth, Is.Zero);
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
                em.DeleteEntity(bridge);
                Assert.That(levels.TryCross(diver, false), Is.True);
                Assert.That(em.GetComponent<TransformComponent>(diver).MapUid, Is.EqualTo(below));
                var breath = new InhaleLocationEvent();
                em.EventBus.RaiseLocalEvent(diver, ref breath);
                Assert.That(breath.Gas?.GetMoles(Gas.WaterVapor), Is.Positive);
                Assert.That(breath.Gas?.GetMoles(Gas.Oxygen), Is.Zero);
                var supplied = new GasMixture(0.5f);
                var gear = new InhaleLocationEvent(supplied);
                em.EventBus.RaiseLocalEvent(diver, ref gear);
                Assert.That(gear.Gas, Is.SameAs(supplied));
                Assert.That(levels.TryCross(diver, true), Is.True);
                Assert.That(em.GetComponent<TransformComponent>(diver).MapUid, Is.EqualTo(ground));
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

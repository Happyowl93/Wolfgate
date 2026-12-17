#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Pair;
using Content.Server._WG.Liquids;
using Content.Server.Fluids.Components;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._WG.Liquids;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Damage;
using Content.Shared.Gravity;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._WG.Liquids;

/// <summary>Exercise the actual spray, impact and touch entry points.</summary>
[TestFixture]
public sealed class SplashTest
{
    [Test]
    public async Task SprayAndImpact()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var grid = (await pair.CreateTestMap()).Grid;
        var maps = server.System<SharedMapSystem>();
        var tiles = server.ResolveDependency<ITileDefinitionManager>();
        var em = server.EntMan;
        var basins = server.System<WGBasinSystem>();
        var puddles = server.System<PuddleSystem>();
        var splash = server.System<WGSplashSystem>();
        var solutions = server.System<SharedSolutionContainerSystem>();
        var xf = server.System<SharedTransformSystem>();
        EntityCoordinates Pos(int x, int y) => maps.GridTileToLocal(grid, grid.Comp, new Vector2i(x, y));
        TileRef TileAt(int x, int y) => maps.GetTileRef(grid, grid.Comp, new Vector2i(x, y));
        await server.WaitAssertion(() =>
        {
            var cells = new List<(Vector2i, Tile)>();
            for (var y = -2; y <= 13; y++)
            for (var x = -7; x <= 6; x++)
                cells.Add((new Vector2i(x, y), new Tile(tiles[y >= 3 ? "WGBasin" : "FloorSteel"].TileId)));
            maps.SetTiles(grid.Owner, grid.Comp, cells);
            var grav = em.EnsureComponent<GravityComponent>(grid);
            grav.Enabled = grav.Inherent = true;

            void Fire(int row, string id)
            {
                var user = em.SpawnAttachedTo("MobHuman", Pos(0, row));
                var item = em.SpawnAttachedTo(id, Pos(0, row));
                Assert.That(solutions.TryGetSolution(item, "spray", out var sol, out var contents), Is.True);
                if (id == "FireExtinguisher")
                {
                    server.System<ItemToggleSystem>().TryActivate(item, user);
                    solutions.SplitSolution(sol!.Value, contents!.Volume - 10);
                }
                var before = contents!.Volume;
                var spawns = new List<EntityUid>();
                void Spawned(Entity<MetaDataComponent> obj) => spawns.Add(obj.Owner);
                em.EntityInitialized += Spawned;
                try
                {
                    server.System<SpraySystem>().Spray((item, em.GetComponent<SprayComponent>(item)), user,
                        xf.ToMapCoordinates(Pos(3, row)));
                }
                finally
                {
                    em.EntityInitialized -= Spawned;
                }
                TestContext.Out.WriteLine($"{id} row {row} used {(before - contents.Volume).Float()}u and spawned {spawns.Count} entities");
                Assert.That((before - contents.Volume).Float(), Is.EqualTo(10f));
                if (row != 1)
                {
                    Assert.That(spawns.Count, Is.LessThanOrEqualTo(1), "Only the sound may spawn here");
                    foreach (var spawned in spawns)
                        Assert.That(em.HasComponent<AudioComponent>(spawned), Is.True);
                }
            }

            var dropped = em.SpawnAttachedTo("Bucket", Pos(-5, 0));
            puddles.TrySplashSpillAt(dropped, Pos(-5, 0), new Solution("Water", 40), out var center, sound: false);
            Assert.That(puddles.CurrentVolume(center).Float(), Is.EqualTo(40f));
            for (var y = -1; y <= 1; y++)
            for (var x = -6; x <= -4; x++)
                Assert.That(puddles.TryGetPuddle(TileAt(x, y), out _), Is.EqualTo(x == -5 && y == 0));

            Fire(0, "SprayBottleWater");
            var film = 0f;
            for (var i = 1; i <= 3; i++)
                film += splash.FilmVolume(grid, new Vector2i(i, 0)).Float();
            Assert.That(film, Is.EqualTo(10f).Within(0.01f));

            var at = new Vector2i(3, 0);
            var prior = splash.FilmVolume(grid, at).Float();
            Assert.That(prior, Is.GreaterThan(0));
            puddles.TrySpillAt(TileAt(3, 0), new Solution("Water", 5), out var merged, false);
            Assert.That(puddles.CurrentVolume(merged).Float(), Is.EqualTo(prior + 5f).Within(0.01f));
            Assert.That(splash.FilmVolume(grid, at).Float(), Is.Zero);

            em.SpawnAttachedTo("WallSolid", Pos(2, 1));
            var protectedMob = em.SpawnAttachedTo("MobHuman", Pos(3, 1));
            Fire(1, "SprayBottleWater");
            Assert.That(em.HasComponent<WGCoatingComponent>(protectedMob), Is.False);
            Assert.That(puddles.TryGetPuddle(TileAt(1, 1), out var puddle), Is.True);
            Assert.That(puddles.CurrentVolume(puddle).Float(), Is.EqualTo(10f));

            puddles.TrySpillAt(TileAt(1, 5), new Solution("Water", 1), out _, false);
            Fire(5, "SprayBottleWater");
            Fire(8, "FireExtinguisher");
            Assert.That(basins.Contents(grid, new Vector2i(1, 5))?.Volume.Float(), Is.EqualTo(21f));

            var bucket = em.SpawnAttachedTo("Bucket", Pos(0, 11));
            var left = em.SpawnAttachedTo("MobHuman", Pos(-1, 11));
            var right = em.SpawnAttachedTo("MobHuman", Pos(1, 11));
            puddles.TrySplashSpillAt(bucket, Pos(0, 11), new Solution("Blood", 90), out _, sound: false);
            foreach (var target in new[] { left, right })
                Assert.That(em.GetComponent<WGCoatingComponent>(target).Visible.Coverage, Is.EqualTo(15f / 18f).Within(0.001f));
            Assert.That(basins.Contents(grid, new Vector2i(1, 5))?.Volume.Float(), Is.EqualTo(81f));

            var actor = em.SpawnAttachedTo("MobHuman", Pos(0, 11));
            Assert.That(solutions.TryGetDrainableSolution(bucket, out var drain, out _), Is.True);
            solutions.TryAddSolution(drain!.Value, new Solution("Blood", 30));
            var swing = new MeleeHitEvent(new List<EntityUid>(), actor, bucket, new DamageSpecifier(), Vector2.UnitX);
            em.EventBus.RaiseLocalEvent(bucket, swing);
            Assert.That(swing.Handled, Is.True);
            Assert.That(em.GetComponent<WGCoatingComponent>(right).Visible.Coverage, Is.EqualTo(1f));
            Assert.That(em.GetComponent<WGCoatingComponent>(left).Visible.Coverage, Is.LessThan(1f));
            Assert.That(basins.Contents(grid, new Vector2i(1, 5))?.Volume.Float(), Is.EqualTo(101f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CoatingAndWaterReplicateIndependently()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var client = pair.Client;
        var grid = (await pair.CreateTestMap()).Grid;
        var maps = server.System<SharedMapSystem>();
        var tiles = server.ResolveDependency<ITileDefinitionManager>();
        var coats = server.System<WGCoatingSystem>();
        EntityUid mob = default, coat = default;
        void Lay(string id) => maps.SetTile(grid, Vector2i.Zero, new Tile(tiles[id].TileId));
        await server.WaitPost(() =>
        {
            Lay("WGSeaShallows");
            mob = server.EntMan.SpawnAttachedTo("MobHuman", maps.GridTileToLocal(grid, grid.Comp, Vector2i.Zero));
            server.PlayerMan.SetAttachedEntity(pair.Player!, mob);
            coat = server.EntMan.SpawnAttachedTo("ClothingOuterCoatLab", server.EntMan.GetComponent<TransformComponent>(mob).Coordinates);
            Assert.That(server.System<InventorySystem>().TryEquip(mob, coat, "outerClothing", silent: true, force: true));
            coats.Stain(mob, Color.Red, WGFinish.Blood, 1f);
        });
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        var viewer = client.EntMan.GetEntity(server.EntMan.GetNetEntity(mob));
        var garment = client.EntMan.GetEntity(server.EntMan.GetNetEntity(coat));
        void Check(bool wet, bool stained)
        {
            client.System<Content.Client._WG.Liquids.WGCoatingVisualsSystem>().FrameUpdate(0f);
            client.System<Content.Client._Mono.Tiles.TileEntityShaderSystem>().FrameUpdate(0f);
            var icon = client.System<Content.Client._WG.Liquids.WGCoatingVisualsSystem>().InventoryPass(garment);
            Assert.That(icon?.Count ?? 0, Is.EqualTo(stained ? 1 : 0));
            var sprites = client.System<Robust.Client.GameObjects.SpriteSystem>();
            Assert.That(sprites.HasPostShader(viewer, "WGCoating"), Is.EqualTo(stained));
            Assert.That(sprites.HasPostShader(viewer, "TileEntityShader"), Is.EqualTo(wet));
        }
        await client.WaitAssertion(() => Check(true, true));
        await server.WaitPost(() => Lay("FloorSteel"));
        await pair.RunTicksSync(16);
        await client.WaitAssertion(() => Check(false, true));
        await server.WaitPost(() => coats.Wash(mob));
        await pair.RunTicksSync(16);
        await client.WaitAssertion(() => Check(false, false));
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SelfSprayAndExamine()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var grid = (await pair.CreateTestMap()).Grid;
        var pos = server.System<SharedMapSystem>().GridTileToLocal(grid, grid.Comp, Vector2i.Zero);
        var em = server.EntMan;
        var solutions = server.System<SharedSolutionContainerSystem>();
        EntityUid wearer = default, coat = default;
        string Examine(EntityUid target, bool close = true)
        {
            var ev = new ExaminedEvent(new FormattedMessage(), target, wearer, close, false);
            em.EventBus.RaiseLocalEvent(target, ev);
            return ev.GetTotalMessage().ToString();
        }

        await server.WaitAssertion(() =>
        {
            wearer = em.SpawnAttachedTo("MobHuman", pos);
            coat = em.SpawnAttachedTo("ClothingOuterCoatLab", pos);
            Assert.That(server.System<InventorySystem>().TryEquip(wearer, coat, "outerClothing", silent: true, force: true));
            var hands = server.System<SharedHandsSystem>();
            var cleaner = em.SpawnAttachedTo("SprayBottleSpaceCleaner", pos);
            Assert.That(hands.TryPickupAnyHand(wearer, cleaner));
            Assert.That(solutions.TryGetSolution(cleaner, "spray", out _, out var mix));
            var coats = server.System<WGCoatingSystem>();
            coats.Stain(wearer, Color.Red, WGFinish.Blood, 1f);
            Assert.That(Examine(wearer), Does.Contain("soaked in blood"));
            Assert.That(Examine(coat), Does.Contain("soaked in blood"));
            Assert.That(Examine(wearer, false), Does.Not.Contain("soaked in blood"));
            var click = new AfterInteractEvent(wearer, cleaner, wearer, pos.Offset(new Vector2(0.25f, 0f)), true);
            em.EventBus.RaiseLocalEvent(cleaner, click);
            Assert.That(click.Handled);
            Assert.That(mix!.Volume.Float(), Is.EqualTo(90f));
            Assert.That(em.HasComponent<WGCoatingComponent>(wearer), Is.False);
            Assert.That(em.HasComponent<WGCoatingComponent>(coat), Is.False);
            Assert.That(Examine(wearer), Does.Not.Contain("soaked in blood"));
            em.EventBus.RaiseLocalEvent(cleaner, new UseInHandEvent(wearer));
            Assert.That(mix.Volume.Float(), Is.EqualTo(90f), "Cooldown should prevent a second dose.");

            var bottle = em.SpawnAttachedTo("SprayBottleSpaceCleaner", pos);
            Assert.That(hands.TryPickupAnyHand(wearer, bottle));
            coats.Stain(wearer, Color.Red, WGFinish.Blood, 1f);
            em.EventBus.RaiseLocalEvent(bottle, new UseInHandEvent(wearer));
            Assert.That(em.HasComponent<WGCoatingComponent>(wearer), Is.False);
            var reactive = server.System<ReactiveSystem>();
            for (var i = 0; i < 3; i++)
                reactive.DoEntityReaction(wearer, new Solution("Ethanol", 10), ReactionMethod.Touch);
            Assert.That(em.GetComponent<WGCoatingComponent>(coat).Visible.Coverage, Is.LessThan(0.3f));
            Assert.That(Examine(wearer), Does.Contain("damp with alcohol"));
            Assert.That(Examine(coat), Does.Contain("damp with alcohol"));
        });
        await pair.RunSeconds(12);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<WGCoatingComponent>(coat), Is.False);
            Assert.That(em.HasComponent<WGCoatingComponent>(wearer), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StainFollowsGarment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var grid = (await pair.CreateTestMap()).Grid;
        var pos = server.System<SharedMapSystem>().GridTileToLocal(grid, grid.Comp, Vector2i.Zero);
        var em = server.EntMan;
        var inventory = server.System<InventorySystem>();
        var reactive = server.System<ReactiveSystem>();
        await server.WaitAssertion(() =>
        {
            var first = em.SpawnAttachedTo("MobHuman", pos);
            var second = em.SpawnAttachedTo("MobHuman", pos);
            var coat = em.SpawnAttachedTo("ClothingOuterCoatLab", pos);
            Assert.That(inventory.TryEquip(first, coat, "outerClothing", silent: true, force: true), Is.True);
            reactive.DoEntityReaction(first, new Solution("Blood", 9), ReactionMethod.Touch);
            var stain = em.GetComponent<WGCoatingComponent>(coat).Visible;
            Assert.That(stain.Finish, Is.EqualTo(WGFinish.Blood));
            Assert.That(stain.Coverage, Is.EqualTo(0.5f));
            Assert.That(em.GetComponent<WGCoatingComponent>(first).Visible, Is.EqualTo(stain));
            Assert.That(inventory.TryUnequip(first, "outerClothing", silent: true, force: true), Is.True);
            Assert.That(em.HasComponent<WGCoatingComponent>(first), Is.False);
            Assert.That(inventory.TryEquip(second, coat, "outerClothing", silent: true, force: true), Is.True);
            Assert.That(em.GetComponent<WGCoatingComponent>(second).Visible, Is.EqualTo(stain));
            reactive.DoEntityReaction(second, new Solution("SpaceCleaner", 2), ReactionMethod.Touch);
            Assert.That(em.HasComponent<WGCoatingComponent>(second), Is.False);
            Assert.That(em.HasComponent<WGCoatingComponent>(coat), Is.False);

            var mech = em.SpawnAttachedTo("MechGygax", pos);
            reactive.DoEntityReaction(mech, new Solution("SulfuricAcid", 12), ReactionMethod.Touch);
            Assert.That(em.GetComponent<WGCoatingComponent>(mech).Visible.Finish, Is.EqualTo(WGFinish.Acid));
            reactive.DoEntityReaction(mech, new Solution("Water", 10), ReactionMethod.Touch);
            Assert.That(em.GetComponent<WGCoatingComponent>(mech).Visible.Finish, Is.EqualTo(WGFinish.Water));
        });
        await pair.CleanReturnAsync();
    }
}

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._WG.BloodTrail;
using Content.Server._WG.Liquids;
using Content.Server.Carrying;
using Content.Server.Decals;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared._Shitmed.Medical.Surgery.Steps.Parts;
using Content.Shared._WG.Liquids;
using Content.Shared._WG.WolfWeather;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Fluids;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Movement.Pulling.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._WG.Liquids;

/// <summary>Blood changes surfaces without creating new reagent or refreshing old stains.</summary>
[TestFixture]
public sealed class BloodContactTest
{
    [Test]
    public async Task TracksFollowShoesAndWashOff()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var pos = (await pair.CreateTestMap()).GridCoords;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var a = em.SpawnEntity("MobHuman", pos);
            var b = em.SpawnEntity("MobHuman", pos);
            var boots = em.SpawnEntity("ClothingShoesColorBlack", pos);
            var inv = server.System<InventorySystem>();
            var coats = server.System<WGCoatingSystem>();
            var prints = server.System<FootPrintsSystem>();
            prints.Stain(a, Color.Blue);
            Assert.That(inv.TryEquip(a, boots, "shoes", silent: true, force: true));
            var first = em.GetComponent<FootPrintsComponent>(a);
            Assert.That(first.PrintsColor.A, Is.Zero);
            coats.WetSoles(a, new Solution("Blood", 5), 5);
            prints.Stain(a, Color.Red.WithAlpha(0.6f), true);
            Assert.That(inv.TryUnequip(a, "shoes", silent: true, force: true));
            Assert.That(first.PrintsColor, Is.EqualTo(Color.Blue));
            Assert.That(inv.TryEquip(b, boots, "shoes", silent: true, force: true));
            var second = em.GetComponent<FootPrintsComponent>(b);
            Assert.That(second.PrintsColor, Is.EqualTo(Color.Red.WithAlpha(0.6f)));
            coats.Wash(boots);
            Assert.That(second.PrintsColor.A, Is.Zero);
            Assert.That(first.PrintsColor, Is.EqualTo(Color.Blue));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScrubWallAndRinseEquipment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var grid = (await pair.CreateTestMap()).Grid;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            GroundCover.GroundCoverTest.LayOpenGround(pair, grid);
            var maps = server.System<SharedMapSystem>();
            var pos = maps.GridTileToLocal(grid, grid.Comp, Vector2i.Zero);
            var user = em.SpawnAttachedTo("MobHuman", pos);
            var rag = em.SpawnAttachedTo("RagItem", pos);
            var wall = em.SpawnAttachedTo("WallSolid", maps.GridTileToLocal(grid, grid.Comp, new Vector2i(1, 0)));
            var sink = em.SpawnAttachedTo("Sink", pos);
            var coats = server.System<WGCoatingSystem>();
            var interact = server.System<SharedInteractionSystem>();
            var solutions = server.System<SharedSolutionContainerSystem>();
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, rag));
            coats.Stain(wall, Color.Red, WGFinish.Blood, 0.3f);
            Assert.That(interact.InteractUsing(user, rag, wall, pos));
            Assert.That(em.HasComponent<WGCoatingComponent>(wall), Is.False);
            Assert.That(em.HasComponent<WGCoatingComponent>(rag));
            Assert.That(solutions.TryGetDrainableSolution(sink, out _, out var tank));
            var before = tank!.Volume;
            Assert.That(interact.InteractUsing(user, rag, sink, pos));
            Assert.That(tank.Volume, Is.EqualTo(before - 5));
            Assert.That(em.HasComponent<WGCoatingComponent>(rag), Is.False);

            var cell = new Vector2i(0, 1);
            maps.SetTile(grid, cell, new Tile(server.ResolveDependency<ITileDefinitionManager>()["WGBasin"].TileId));
            var tile = maps.GetTileRef(grid, grid.Comp, cell);
            var pool = server.System<WGBasinSystem>();
            var at = maps.GridTileToLocal(grid, grid.Comp, cell);
            Assert.That(pool.TryPour(tile, new Solution("Water", 50)));
            coats.Stain(rag, Color.Red, WGFinish.Blood, 0.5f);
            Assert.That(interact.RangedInteractDoBefore(user, rag, null, at, false), Is.False);
            Assert.That(interact.RangedInteractDoBefore(user, rag, null, at, true));
            Assert.That(em.HasComponent<WGCoatingComponent>(rag), Is.False);
            Assert.That(pool.Contents(grid, cell)!.Volume.Float(), Is.EqualTo(45f));
            Assert.That(pool.TryPour(tile, new Solution("Blood", 5)));
            coats.Stain(rag, Color.Red, WGFinish.Blood, 0.5f);
            Assert.That(interact.RangedInteractDoBefore(user, rag, null, at, true), Is.False);
            Assert.That(em.HasComponent<WGCoatingComponent>(rag));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HandlingCasualtiesTransfersOnlyWetBlood()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var pos = (await pair.CreateTestMap()).GridCoords;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", pos);
            var patient = em.SpawnEntity("MobHuman", pos);
            var gloves = em.SpawnEntity("ClothingHandsGlovesColorBlack", pos);
            Assert.That(server.System<InventorySystem>().TryEquip(user, gloves, "gloves", silent: true, force: true));
            var coats = server.System<WGCoatingSystem>();
            coats.Stain(patient, Color.Green, WGFinish.Blood, 1f);
            var source = em.GetComponent<WGCoatingComponent>(patient);
            var now = server.ResolveDependency<IGameTiming>().CurTime;
            source.Own = source.Own with { WetUntil = now + TimeSpan.FromSeconds(12.5) };
            void Pull() => em.EventBus.RaiseLocalEvent(patient, new PullStartedMessage(user, patient));
            Pull();
            var smear = em.GetComponent<WGCoatingComponent>(gloves).Own;
            Assert.That(smear.Coverage, Is.EqualTo(0.06f).Within(0.001f));
            Assert.That(smear.Coverage + source.Own.Coverage, Is.EqualTo(1f).Within(0.001f));
            Assert.That(smear.WetUntil, Is.EqualTo(source.Own.WetUntil));
            coats.Wash(gloves);
            source.Own = source.Own with { WetUntil = now };
            Pull();
            Assert.That(em.HasComponent<WGCoatingComponent>(gloves), Is.False);

            var step = em.SpawnEntity(null, pos);
            em.EnsureComponent<SurgeryStepComponent>(step);
            var part = em.SpawnEntity(null, pos);
            em.EnsureComponent<IncisionOpenComponent>(part);
            var surgery = new SurgeryStepEvent(user, patient, part, new List<EntityUid>(), step);
            em.EventBus.RaiseLocalEvent(step, ref surgery);
            Assert.That(em.GetComponent<WGCoatingComponent>(gloves).Own.Finish, Is.EqualTo(WGFinish.Blood));
            coats.Stain(patient, Color.Green, WGFinish.Blood, 1f);
            server.System<SharedTransformSystem>().SetParent(patient, user);
            em.EnsureComponent<BeingCarriedComponent>(patient);
            Assert.That(em.GetComponent<WGCoatingComponent>(user).Own.Coverage, Is.EqualTo(0.25f).Within(0.001f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RainWashesOnlyExposedBlood()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var decals = server.System<DecalSystem>();
        var blood = server.System<WGBloodDecalSystem>();
        var weather = server.System<SharedWolfWeatherSystem>();
        var bounds = new Box2(0, 0, 4, 4);
        var em = server.EntMan;
        EntityUid table = default;
        await server.WaitAssertion(() =>
        {
            GroundCover.GroundCoverTest.LayOpenGround(pair, map.Grid);
            foreach (var i in new[] { 1, 2, 3 })
            {
                var point = new Vector2(i, i);
                Assert.That(decals.TryAddDecal("FootprintDragging1", new EntityCoordinates(map.Grid, point),
                    out var id, Color.Red, cleanable: true));
                if (i != 3)
                    blood.Track(map.Grid, id, point + new Vector2(0.5f), Color.Red);
            }
            table = em.SpawnAttachedTo("Table", new EntityCoordinates(map.Grid, 4.5f, 4.5f));
            var coats = server.System<WGCoatingSystem>();
            coats.Stain(table, Color.Red, WGFinish.Blood, 0.3f);
            var coat = em.GetComponent<WGCoatingComponent>(table);
            coat.Own = coat.Visible = coat.Own with { WetUntil = TimeSpan.Zero };
        });
        await server.WaitRunTicks(pair.SecondsToTicks(4));
        await server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<WGCoatingComponent>(table));
            weather.SetWeather(map.MapUid, "WGRainHeavy", null, 0);
        });
        await server.WaitRunTicks(pair.SecondsToTicks(13));
        await server.WaitAssertion(() =>
        {
            var marks = decals.GetDecalsIntersecting(map.Grid, bounds);
            Assert.That(marks.Count(entry => entry.Decal.Color?.R < 1f), Is.EqualTo(2));
        });
        await server.WaitRunTicks(pair.SecondsToTicks(36));
        await server.WaitAssertion(() =>
        {
            var marks = decals.GetDecalsIntersecting(map.Grid, bounds);
            Assert.That(em.HasComponent<WGCoatingComponent>(table), Is.False);
            Assert.That(marks, Has.Count.EqualTo(2));
            Assert.That(marks.Any(entry => entry.Decal.Color == Color.Red));
            Assert.That(marks.Any(entry => entry.Decal.Coordinates == new Vector2(2, 2) &&
                entry.Decal.Color?.R is > 0.6f and < 0.7f && entry.Decal.Color?.A == 1f));
            weather.SetWeather(map.MapUid, null, null, 0);
        });
        await pair.CleanReturnAsync();
    }
}

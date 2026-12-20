#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Tests._WG.Numob;
using Content.Server._WG.Carcinoma;
using Content.Server._WG.CavernEncounters;
using Content.Server._WG.Numob;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using static Content.IntegrationTests.Tests._WG.Caverns.CavernFixture;

namespace Content.IntegrationTests.Tests._WG.Carcinoma;

/// <summary>Exercise the generated chamber and a complete extraction with ordinary chemistry jugs.</summary>
[TestFixture]
[TestOf(typeof(WGProgenitorHeartSystem))]
public sealed class ProgenitorHeartTest
{
    /// <summary>The Gut has room for a heart on its real cavern seed.</summary>
    [Test]
    public async Task GutPlacesHeart()
    {
        await using var pair = await PoolManager.GetServerClient();
        await EnableCaverns(pair);
        await DisableClaims(pair);
        var world = await BuildWorld(pair, "WGSurfaceCarcinoma");
        var server = pair.Server;
        var em = server.EntMan;
        try
        {
            await server.WaitAssertion(() =>
            {
                var encounters = server.System<WGCavernEncounterSystem>();
                var sites = em.GetComponent<WGCavernEncounterLayerComponent>(world.Cavern).Sites
                    .Where(site => site.Encounter.Id == "WGProgenitorChamber").ToArray();
                Assert.That(sites.Length, Is.InRange(1, 2));
                Assert.That(sites.Any(site => encounters.TryActivate(world.Cavern, site)
                    && site.Spawned.Any(uid => em.HasComponent<WGProgenitorHeartComponent>(uid))));
            });
        }
        finally
        {
            await Teardown(pair, world);
        }

        await pair.CleanReturnAsync();
    }

    /// <summary>A real player at the tap wakes the pack, which must notice the intruder.</summary>
    [Test]
    public async Task PackSeesCrew()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid uid = default, crew = default;
        var previous = pair.Player!.AttachedEntity;
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 16, 16, gravity: true);
            var centre = NumobTestKit.Tile(map, 8, 8);
            uid = em.SpawnAttachedTo("WGProgenitorHeart", centre);
            crew = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 9, 8));
            server.PlayerMan.SetAttachedEntity(pair.Player, crew);
            var jug = em.SpawnAttachedTo("Jug", centre);
            Assert.That(server.System<ItemSlotsSystem>().TryInsert(uid, "collector", jug, null));
        });
        await pair.RunSeconds(3f);
        await server.WaitAssertion(() =>
        {
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            Assert.That(heart.Defenders.Count, Is.EqualTo(3));
            Assert.That(heart.Defenders.Any(guard =>
                em.GetComponent<MobSensesComponent>(guard).Known.Any(target => target.Uid == crew)));
            server.PlayerMan.SetAttachedEntity(pair.Player, previous);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Switching vessels and leaving the chamber cannot skip waves or duplicate ichor.</summary>
    [Test]
    public async Task PumpWithCrew()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var slots = server.System<ItemSlotsSystem>();
        var chemistry = server.System<SharedSolutionContainerSystem>();
        var hearts = server.System<WGProgenitorHeartSystem>();
        var groups = server.System<MobGroupSystem>();
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 16, 16, gravity: true);
            var centre = NumobTestKit.Tile(map, 8, 8);
            var uid = em.SpawnAttachedTo("WGProgenitorHeart", centre);
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            var jug = em.SpawnAttachedTo("Jug", centre);
            Assert.That(chemistry.TryGetRefillableSolution(jug, out var solution, out var liquid));
            Assert.That(chemistry.TryAddReagent(solution!.Value, "Water", 1));
            Assert.That(slots.TryInsert(uid, "collector", jug, null), Is.False);
            jug = em.SpawnAttachedTo("Jug", centre);
            Assert.That(slots.TryInsert(uid, "collector", jug, null));
            hearts.Pump((uid, heart));
            Assert.That(heart.NextWave, Is.Zero);

            var crew = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 9, 8));
            var previous = pair.Player!.AttachedEntity;
            server.PlayerMan.SetAttachedEntity(pair.Player, crew);
            // A sealed room cannot farm the heart without facing defenders.
            var walls = new List<EntityUid>();
            for (var x = -2; x <= 2; x++)
            {
                for (var y = -2; y <= 2; y++)
                {
                    if (Math.Abs(x) == 2 || Math.Abs(y) == 2)
                        walls.Add(em.SpawnAttachedTo("WallSolid", NumobTestKit.Tile(map, 8 + x, 8 + y)));
                }
            }

            hearts.Pump((uid, heart));
            Assert.That(heart.NextWave, Is.Zero, "A sealed heart cannot start pumping.");
            foreach (var wall in walls)
                em.DeleteEntity(wall);

            var totals = new[] { 25, 60, 95, 130, 175, 220, 285, 350, 425, 500 };
            var collected = FixedPoint2.Zero;
            var avatars = 0;
            for (var wave = 0; wave < totals.Length; wave++)
            {
                while (heart.Seconds < (wave + 1) * 30)
                {
                    Assert.That(chemistry.TryGetRefillableSolution(jug, out _, out liquid));
                    if (liquid!.AvailableVolume == 0)
                    {
                        collected += liquid.GetTotalPrototypeQuantity("WGProgenitorIchor");
                        Assert.That(slots.TryEject(uid, "collector", null, out _));
                        var before = heart.Delivered;
                        hearts.Pump((uid, heart));
                        Assert.That(heart.Delivered, Is.EqualTo(before));
                        jug = em.SpawnAttachedTo("Jug", centre);
                        Assert.That(slots.TryInsert(uid, "collector", jug, null));
                    }

                    var last = heart.Delivered;
                    hearts.Pump((uid, heart));
                    Assert.That(heart.Delivered, Is.GreaterThan(last));
                }

                Assert.That(heart.Delivered, Is.EqualTo(FixedPoint2.New(totals[wave])));
                Assert.That(heart.NextWave, Is.EqualTo(wave + 1));
                Assert.That(heart.Defenders.Count, Is.InRange(1, heart.MaxAlive));
                foreach (var guard in heart.Defenders)
                {
                    Assert.That(em.GetComponent<NumobComponent>(guard).ActiveRoot?.Id, Is.EqualTo("WGNumobCompound"));
                    Assert.That(em.GetComponent<WGHeartDefenderComponent>(guard).Heart, Is.EqualTo(uid));
                    if (em.GetComponent<MetaDataComponent>(guard).EntityPrototype!.ID == "WGHeartAvatar")
                    {
                        Assert.That(wave, Is.EqualTo(8));
                        avatars++;
                    }
                }

                if (wave == 0)
                {
                    Assert.That(groups.SameGroup(heart.Defenders.First(), heart.Defenders.Last()));
                    var cap = heart.MaxAlive;
                    heart.MaxAlive = heart.Defenders.Count;
                    hearts.Pump((uid, heart));
                    Assert.That(heart.NextWave, Is.EqualTo(1), "A full chamber must wait for a free defender slot.");
                    Assert.That(heart.Delivered, Is.EqualTo(FixedPoint2.New(25)));
                    heart.MaxAlive = cap;
                }

                foreach (var guard in heart.Defenders)
                    em.DeleteEntity(guard);
            }

            hearts.Pump((uid, heart));
            Assert.That(avatars, Is.EqualTo(1));
            Assert.That(chemistry.TryGetRefillableSolution(jug, out _, out liquid));
            Assert.That(collected + liquid!.GetTotalPrototypeQuantity("WGProgenitorIchor"), Is.EqualTo(FixedPoint2.New(500)));
            Assert.That(slots.TryEject(uid, "collector", null, out _));
            Assert.That(slots.TryInsert(uid, "collector", jug, null), Is.False);
            server.PlayerMan.SetAttachedEntity(pair.Player, previous);
        });
        await pair.CleanReturnAsync();
    }
}

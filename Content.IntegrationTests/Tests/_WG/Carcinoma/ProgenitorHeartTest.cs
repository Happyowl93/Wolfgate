#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Tests._WG.Numob;
using Content.Server._WG.Carcinoma;
using Content.Server._WG.CavernEncounters;
using Content.Server._WG.LivingWorld;
using Content.Server._WG.Numob;
using Content.Shared._WG.LivingWorld;
using Content.Shared.Audio;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Spawners;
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
            NumobTestKit.Floor(pair, map, 26, 26, gravity: true);
            var centre = NumobTestKit.Tile(map, 13, 13);
            uid = em.SpawnAttachedTo("WGProgenitorHeart", centre);
            crew = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 14, 13));
            server.PlayerMan.SetAttachedEntity(pair.Player, crew);
            var jug = em.SpawnAttachedTo("Jug", centre);
            Assert.That(server.System<ItemSlotsSystem>().TryInsert(uid, "collector", jug, null));
        });
        await pair.RunSeconds(3f);
        await server.WaitAssertion(() =>
        {
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            Assert.That(heart.Defenders.Count, Is.EqualTo(5));
            Assert.That(heart.Defenders.Any(guard =>
                em.GetComponent<MobSensesComponent>(guard).Known.Any(target => target.Uid == crew)));
            server.PlayerMan.SetAttachedEntity(pair.Player, previous);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Two conductors give one bonus, blocked by walls, distance and chamber boundaries.</summary>
    [Test]
    public async Task PackSignal()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid runner = default, distant = default, neighbour = default, specialist = default;
        var conductors = new List<EntityUid>();
        var walls = new List<EntityUid>();

        EntityUid Guard(EntityUid heart, string proto, int x, int y)
        {
            var guard = NumobTestKit.Mob(em, proto, NumobTestKit.Tile(map, x, y));
            em.GetComponent<WGHeartDefenderComponent>(guard).Heart = heart;
            em.GetComponent<WGProgenitorHeartComponent>(heart).Defenders.Add(guard);
            return guard;
        }

        float Speed(EntityUid guard) => em.GetComponent<MovementSpeedModifierComponent>(guard).SprintSpeedModifier;

        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 16, 16, gravity: true);
            var heart = em.SpawnAttachedTo("WGProgenitorHeart", NumobTestKit.Tile(map, 5, 5));
            var other = em.SpawnAttachedTo("WGProgenitorHeart", NumobTestKit.Tile(map, 8, 5));
            conductors.Add(Guard(heart, "WGHeartConductor", 4, 7));
            conductors.Add(Guard(heart, "WGHeartConductor", 4, 9));
            runner = Guard(heart, "WGHeartLeukocyte", 8, 8);
            distant = Guard(heart, "WGHeartLeukocyte", 12, 8);
            neighbour = Guard(other, "WGHeartLeukocyte", 5, 7);
            specialist = Guard(heart, "WGHeartSpitter", 5, 9);
        });
        await pair.RunSeconds(1.2f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Speed(runner), Is.EqualTo(1.2f).Within(0.001f));
            Assert.That(Speed(distant), Is.EqualTo(1f));
            Assert.That(Speed(neighbour), Is.EqualTo(1f));
            Assert.That(Speed(specialist), Is.EqualTo(1f));
            foreach (var source in conductors)
                Assert.That(Speed(source), Is.EqualTo(1f));

            for (var y = 6; y <= 10; y++)
                walls.Add(em.SpawnAttachedTo("WallSolid", NumobTestKit.Tile(map, 6, y)));
        });
        await pair.RunSeconds(1.2f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Speed(runner), Is.EqualTo(1f));
            foreach (var wall in walls)
                em.DeleteEntity(wall);
        });
        await pair.RunSeconds(1.2f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Speed(runner), Is.EqualTo(1.2f).Within(0.001f));
            foreach (var source in conductors)
                server.System<MobStateSystem>().ChangeMobState(source, MobState.Dead);
        });
        await pair.RunSeconds(1.2f);
        await server.WaitAssertion(() => Assert.That(Speed(runner), Is.EqualTo(1f)));
        await pair.CleanReturnAsync();
    }

    /// <summary>A brood stays with the pack and cannot refill a slot after the burst.</summary>
    [TestCase(10, 3)]
    [TestCase(2, 1)]
    public async Task BroodRespectsCap(int cap, int expected)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var groups = server.System<MobGroupSystem>();
        EntityUid uid = default, ally = default;
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 16, 16, gravity: true);
            uid = em.SpawnAttachedTo("WGProgenitorHeart", NumobTestKit.Tile(map, 8, 8));
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            heart.MaxAlive = cap;
            var mother = NumobTestKit.Mob(em, "WGHeartBroodmother", NumobTestKit.Tile(map, 6, 8));
            ally = NumobTestKit.Mob(em, "WGHeartLeukocyte", NumobTestKit.Tile(map, 10, 8));
            foreach (var guard in new[] { mother, ally })
            {
                em.GetComponent<WGHeartDefenderComponent>(guard).Heart = uid;
                heart.Defenders.Add(guard);
                groups.Refresh(guard);
            }

            server.System<MobStateSystem>().ChangeMobState(mother, MobState.Dead);
        });
        await pair.RunSeconds(1.2f);
        await server.WaitAssertion(() =>
        {
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            Assert.That(heart.Defenders.Count, Is.EqualTo(expected + 1));
            foreach (var child in heart.Defenders.Where(guard => guard != ally))
            {
                Assert.That(em.GetComponent<MetaDataComponent>(child).EntityPrototype!.ID, Is.EqualTo("WGHeartSwarmer"));
                Assert.That(em.GetComponent<WGHeartDefenderComponent>(child).Heart, Is.EqualTo(uid));
                Assert.That(groups.SameGroup(ally, child));
            }

            heart.MaxAlive = 10;
        });
        await pair.RunSeconds(1.2f);
        await server.WaitAssertion(() =>
        {
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            Assert.That(heart.Defenders.Count, Is.EqualTo(expected + 1));
            Assert.That(heart.NextWave, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    private static List<EntityUid> Pustules(IEntityManager em)
    {
        var result = new List<EntityUid>();
        var plants = em.EntityQueryEnumerator<WGReactiveFloraComponent, MetaDataComponent>();
        while (plants.MoveNext(out var uid, out _, out var meta))
        {
            if (meta.EntityPrototype?.ID == "WGHeartPustule")
                result.Add(uid);
        }

        return result;
    }

    /// <summary>Removing the jug cannot cancel a swelling pustule or restart its countdown.</summary>
    [Test]
    public async Task PustuleBurstsAfterDisconnect()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var slots = server.System<ItemSlotsSystem>();
        var hearts = server.System<WGProgenitorHeartSystem>();
        EntityUid pod = default, bystander = default;
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 16, 16, gravity: true);
            var centre = NumobTestKit.Tile(map, 8, 8);
            var uid = em.SpawnAttachedTo("WGProgenitorHeart", centre);
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            var crew = em.SpawnAttachedTo("MobHuman", centre);
            var previous = pair.Player!.AttachedEntity;
            server.PlayerMan.SetAttachedEntity(pair.Player, crew);

            // Resume just before the first quarter of the supply is drawn.
            heart.Seconds = 114;
            heart.NextWave = 4;
            heart.Delivered = 123;
            var jug = em.SpawnAttachedTo("Jug", centre);
            Assert.That(slots.TryInsert(uid, "collector", jug, null));
            hearts.Pump((uid, heart));
            Assert.That(Pustules(em), Is.Empty);
            hearts.Pump((uid, heart));
            var pods = Pustules(em);
            Assert.That(pods, Has.Count.EqualTo(3));
            pod = pods.First();
            Assert.That(slots.TryEject(uid, "collector", null, out _));
            Assert.That(slots.TryInsert(uid, "collector", jug, null));
            hearts.Pump((uid, heart));
            Assert.That(Pustules(em), Is.EquivalentTo(pods));
            Assert.That(slots.TryEject(uid, "collector", null, out _));
            bystander = em.SpawnAttachedTo("MobHuman", em.GetComponent<TransformComponent>(pod).Coordinates);
            server.PlayerMan.SetAttachedEntity(pair.Player, previous);
        });

        FixedPoint2 Slash() => em.GetComponent<DamageableComponent>(bystander).Damage.DamageDict.GetValueOrDefault("Slash");

        await pair.RunSeconds(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<WGReactiveFloraComponent>(pod).State, Is.EqualTo(WGReactiveFloraState.Armed));
            Assert.That(Slash(), Is.EqualTo(FixedPoint2.Zero));
        });
        await pair.RunSeconds(1.5f);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(pod), Is.False);
            Assert.That(Slash(), Is.GreaterThan(FixedPoint2.Zero));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Warnings mark fixed positions. The hazards expire even if the crew unhooks the jug.</summary>
    [TestCase("WGHeartTendril", 133, 5, 149, 2)]
    [TestCase("WGHeartAcid", 166, 6, 199, 2)]
    [TestCase("WGHeartAcid", 216, 8, 298, 2)]
    [TestCase("WGHeartTendril", 279, 10, 447, 3)]
    public async Task FloorResponse(string hazard, int seconds, int wave, int delivered, int perBand)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var slots = server.System<ItemSlotsSystem>();
        var hearts = server.System<WGProgenitorHeartSystem>();
        var acid = hazard == "WGHeartAcid";
        var warning = hazard + "Warning";
        EntityUid crew = default, other = default;

        List<EntityUid> Find(string prototype)
        {
            var result = new List<EntityUid>();
            var query = em.EntityQueryEnumerator<TimedDespawnComponent, MetaDataComponent>();
            while (query.MoveNext(out var uid, out _, out var meta))
            {
                if (meta.EntityPrototype?.ID == prototype)
                    result.Add(uid);
            }

            return result;
        }

        int Burn(EntityUid mob) => em.GetComponent<DamageableComponent>(mob)
            .Damage.DamageDict.GetValueOrDefault("Caustic").Int();

        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 26, 26, gravity: true);
            var centre = NumobTestKit.Tile(map, 13, 13);
            var spot = NumobTestKit.Tile(map, 16, 13);
            var uid = em.SpawnAttachedTo("WGProgenitorHeart", centre);
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            crew = em.SpawnAttachedTo("MobHuman", spot);
            var previous = pair.Player!.AttachedEntity;
            server.PlayerMan.SetAttachedEntity(pair.Player, crew);

            heart.Seconds = seconds;
            heart.NextWave = wave;
            heart.Delivered = delivered;
            var jug = em.SpawnAttachedTo("Jug", centre);
            Assert.That(slots.TryInsert(uid, "collector", jug, null));
            hearts.Pump((uid, heart));
            hearts.Pump((uid, heart));
            Assert.That(slots.TryEject(uid, "collector", null, out _));
            server.PlayerMan.SetAttachedEntity(pair.Player, previous);

            var marks = Find(warning).Select(mark => em.GetComponent<TransformComponent>(mark).Coordinates).ToArray();
            Assert.That(marks, Has.Length.EqualTo(3 * perBand));
            Assert.That(marks, Does.Contain(spot));
            Assert.That(marks, Does.Not.Contain(centre));
            var distances = marks.Select(mark => (mark.Position - centre.Position).Length()).ToArray();
            Assert.That(distances.Count(distance => distance <= 4), Is.EqualTo(perBand));
            Assert.That(distances.Count(distance => distance > 7), Is.EqualTo(perBand));
            var second = marks.First(mark => (mark.Position - centre.Position).Length() > 7);
            Assert.That((second.Position - spot.Position).LengthSquared(), Is.GreaterThanOrEqualTo(9f));
            if (acid)
                em.SpawnAttachedTo("Catwalk", second);
            other = em.SpawnAttachedTo("MobHuman", second);
        });
        await pair.RunSeconds(2.5f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Find(warning), Has.Count.EqualTo(3 * perBand));
            Assert.That(Find(hazard), Is.Empty);
            Assert.That(Burn(crew), Is.Zero);
            Assert.That(em.HasComponent<WGFloraGrabbedComponent>(crew), Is.False);
        });
        await pair.RunSeconds(1.5f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Find(warning), Is.Empty);
            Assert.That(Find(hazard), Has.Count.EqualTo(3 * perBand));
            if (acid)
            {
                Assert.That(em.HasComponent<DamagedByContactComponent>(crew));
                Assert.That(em.HasComponent<DamagedByContactComponent>(other), Is.False);
                return;
            }

            var grab = em.GetComponent<WGFloraGrabbedComponent>(crew);
            Assert.That(em.HasComponent<WGFloraGrabbedComponent>(other));
            var slash = server.ProtoMan.Index<DamageTypePrototype>("Slash");
            server.System<DamageableSystem>().TryChangeDamage(grab.Plant, new DamageSpecifier(slash, 12), true);
            Assert.That(em.HasComponent<WGFloraGrabbedComponent>(crew), Is.False);
        });
        await pair.RunSeconds(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<WGFloraGrabbedComponent>(other), Is.False);
            if (acid)
            {
                Assert.That(Burn(crew), Is.Positive);
                Assert.That(Burn(other), Is.Zero);
            }
        });
        await pair.RunSeconds(acid ? 5.5f : 3.5f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Find(hazard), Is.Empty);
            Assert.That(em.HasComponent<DamagedByContactComponent>(crew), Is.False);
            Assert.That(em.HasComponent<WGFloraGrabbedComponent>(crew), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A dead attendant leaves the jug, the defenders and the exact pump progress for the next crew.</summary>
    [Test]
    public async Task CrewWipePausesExtraction()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var slots = server.System<ItemSlotsSystem>();
        var hearts = server.System<WGProgenitorHeartSystem>();
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 26, 26, gravity: true);
            var centre = NumobTestKit.Tile(map, 13, 13);
            var uid = em.SpawnAttachedTo("WGProgenitorHeart", centre);
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            var jug = em.SpawnAttachedTo("Jug", centre);
            var crew = em.SpawnAttachedTo("MobHuman", centre);
            var previous = pair.Player!.AttachedEntity;
            server.PlayerMan.SetAttachedEntity(pair.Player, crew);
            Assert.That(slots.TryInsert(uid, "collector", jug, null));
            hearts.Pump((uid, heart));
            var guards = heart.Defenders.ToArray();
            var volume = heart.Delivered;
            Assert.That(volume, Is.GreaterThan(FixedPoint2.Zero));

            server.System<MobStateSystem>().ChangeMobState(crew, MobState.Dead);
            for (var i = 0; i < 35; i++)
                hearts.Pump((uid, heart));

            Assert.That(heart.Delivered, Is.EqualTo(volume));
            Assert.That(heart.Seconds, Is.EqualTo(1));
            Assert.That(slots.GetItemOrNull(uid, "collector"), Is.EqualTo(jug));
            server.PlayerMan.SetAttachedEntity(pair.Player, em.SpawnAttachedTo("MobHuman", centre));
            hearts.Pump((uid, heart));
            Assert.That(heart.Delivered, Is.GreaterThan(volume));
            Assert.That(heart.NextWave, Is.EqualTo(1));
            Assert.That(heart.Defenders, Is.EquivalentTo(guards));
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
            NumobTestKit.Floor(pair, map, 26, 26, gravity: true);
            var centre = NumobTestKit.Tile(map, 13, 13);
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

            var crew = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 14, 13));
            var previous = pair.Player!.AttachedEntity;
            server.PlayerMan.SetAttachedEntity(pair.Player, crew);
            // A sealed room cannot farm the heart without facing defenders.
            var walls = new List<EntityUid>();
            for (var x = -2; x <= 2; x++)
            {
                for (var y = -2; y <= 2; y++)
                {
                    if (Math.Abs(x) == 2 || Math.Abs(y) == 2)
                        walls.Add(em.SpawnAttachedTo("WallSolid", NumobTestKit.Tile(map, 13 + x, 13 + y)));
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
                var total = totals[wave];
                var expectedPods = total switch { < 125 => 0, < 250 => 3, < 375 => 7, _ => 12 };
                // Pump runs without advancing simulation time, so every burst is still pending.
                Assert.That(Pustules(em).Count, Is.EqualTo(expectedPods));
                Assert.That(em.GetComponent<AmbientSoundComponent>(uid).Enabled, Is.EqualTo(total < 50));
                if (total is >= 50 and < 500)
                {
                    Assert.That(heart.Heartbeat, Is.Not.Null);
                    var beat = em.GetComponent<AudioComponent>(heart.Heartbeat!.Value);
                    Assert.That(beat.Params.Loop);
                    Assert.That(beat.Params.Pitch, Is.EqualTo(total < 350 ? 1.25f : 1.6f).Within(0.001f));
                }
                else
                    Assert.That(heart.Heartbeat, Is.Null);

                Assert.That(heart.Defenders.Count, Is.EqualTo(heart.Waves[wave].Guards.Count));
                Assert.That(heart.Defenders.Count, Is.InRange(5, heart.MaxAlive));
                foreach (var guard in heart.Defenders)
                {
                    var position = em.GetComponent<TransformComponent>(guard).Coordinates.Position;
                    Assert.That((position - centre.Position).Length(), Is.InRange(10f, 11f));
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
                    heart.MaxAlive = heart.Defenders.Count + 1;
                    hearts.Pump((uid, heart));
                    Assert.That(heart.NextWave, Is.EqualTo(1), "Wait for the whole wave to fit.");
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

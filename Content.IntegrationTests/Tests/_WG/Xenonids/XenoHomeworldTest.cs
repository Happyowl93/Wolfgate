#nullable enable
using System.Numerics;
using Content.Server._WG.Xenonids.EggStasis;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NPC.HTN;
using Content.Shared._WG.Xenonids.EggStasis;
using Content.Shared._WG.Xenonids.Hive;
using Content.Shared._WG.Xenonids.HiveHeart;
using Content.Shared._WG.Xenonids.Weeds;
using Content.Shared.Atmos;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Gravity;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

/// <summary>
/// Xenos at home on Aerumna: they grip grids without gravity but die in vacuum, heal faster near a core, heal on wild
/// weeds whatever their hive, and the wild hive guards itself, leaves spoils and gives up eggs to a stasis case.
/// </summary>
[TestFixture]
public sealed class XenoHomeworldTest
{
    [Test]
    public async Task GripHoldsOnAGridWithoutGravity()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid onGrid = default;
        EntityUid inSpace = default;

        await server.WaitPost(() =>
        {
            entMan.EnsureComponent<GravityComponent>(map.Grid);
            onGrid = entMan.SpawnEntity("CMXenoDrone", map.GridCoords);
            inSpace = entMan.SpawnEntity("CMXenoDrone", new MapCoordinates(new Vector2(200, 200), map.MapId));
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var gravity = server.System<SharedGravitySystem>();
            Assert.That(gravity.IsWeightless(onGrid), Is.False, "A xeno on a grid with its gravity off should grip.");
            Assert.That(gravity.IsWeightless(inSpace), "A xeno off any grid should float.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task VacuumHurtsAfterTheGrace()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var vacuum = await pair.CreateTestMap();
        var air = await pair.CreateTestMap();
        EntityUid exposed = default;
        EntityUid breathing = default;

        await server.WaitPost(() =>
        {
            var moles = new float[Atmospherics.AdjustedNumberOfGases];
            moles[(int) Gas.Oxygen] = 21.824779f;
            moles[(int) Gas.Nitrogen] = 82.10312f;
            server.System<AtmosphereSystem>().SetMapAtmosphere(air.MapUid, false, new GasMixture(moles, Atmospherics.T20C));

            exposed = entMan.SpawnEntity("CMXenoDrone", vacuum.GridCoords);
            breathing = entMan.SpawnEntity("CMXenoDrone", air.GridCoords);
        });

        await pair.RunSeconds(3);
        await server.WaitAssertion(() =>
            Assert.That(Damage(entMan, exposed), Is.EqualTo(FixedPoint2.Zero), "Vacuum shouldn't hurt within the grace."));

        await pair.RunSeconds(6);
        await server.WaitAssertion(() =>
        {
            Assert.That(Damage(entMan, exposed), Is.GreaterThan(FixedPoint2.New(20)), "Vacuum should hurt after the grace.");
            Assert.That(Damage(entMan, breathing), Is.EqualTo(FixedPoint2.Zero), "Air shouldn't hurt.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HeartStrengthensWeedsNearIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var map = await pair.CreateTestMap();
        var rivalMap = await pair.CreateTestMap();
        EntityUid near = default;
        EntityUid far = default;
        EntityUid rival = default;

        await server.WaitPost(() =>
        {
            entMan.SpawnEntity("HiveCoreXeno", map.GridCoords);
            near = entMan.SpawnEntity("CMXenoDrone", map.GridCoords);
            far = entMan.SpawnEntity("CMXenoDrone", new MapCoordinates(map.MapCoords.Position + new Vector2(30, 0), map.MapId));

            var pylon = entMan.SpawnEntity("HivePylonXeno", rivalMap.GridCoords);
            entMan.System<SharedXenoHiveSystem>().SetHive(pylon, entMan.SpawnEntity("CMXenoHive", MapCoordinates.Nullspace));
            rival = entMan.SpawnEntity("CMXenoDrone", rivalMap.GridCoords);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var heart = server.System<WGHiveHeartSystem>();
            Assert.That(heart.GetMultiplier(near), Is.GreaterThan(1.9f), "A hiveless core should double regen beside it.");
            Assert.That(heart.GetMultiplier(far), Is.EqualTo(1f), "The bonus should fade out with distance.");
            Assert.That(heart.GetMultiplier(rival), Is.EqualTo(1f), "Another hive's pylon shouldn't help.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WildWeedsAndXenos()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid drone = default;
        EntityUid wild = default;

        await server.WaitPost(() =>
        {
            entMan.SpawnEntity("WGXenoWeedsWild", map.GridCoords);
            drone = entMan.SpawnEntity("CMXenoDrone", map.GridCoords);
            wild = entMan.SpawnEntity("WGXenoRunnerWild", new MapCoordinates(map.MapCoords.Position + new Vector2(30, 0), map.MapId));
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var hives = server.System<SharedXenoHiveSystem>();
            Assert.That(hives.HasHive(drone), "A spawned drone joins the default hive.");
            Assert.That(server.System<SharedXenoWeedsSystem>().IsOnFriendlyWeeds(drone), "Wild weeds should be friendly to it.");
            Assert.That(hives.HasHive(wild), Is.False, "A wild xeno joins no hive.");
            Assert.That(entMan.HasComponent<HTNComponent>(wild), "A wild xeno runs the guard AI.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CoreLeavesSpoils()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var map = await pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            var core = entMan.SpawnEntity("HiveCoreXeno", map.GridCoords);
            var damage = new DamageSpecifier { DamageDict = { ["Blunt"] = 1300 } };
            server.System<DamageableSystem>().TryChangeDamage(core, damage, true);
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(Count(entMan, "HiveCoreXeno"), Is.Zero, "The core should be destroyed.");
            Assert.That(Count(entMan, "WGXenoRoyalJellyJar"), Is.InRange(1, 2));
            Assert.That(Count(entMan, "ChitinChunk"), Is.InRange(1, 3));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StasisCaseSealsAndHatches()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid? sealedCase = null;
        EntityUid failing = default;

        await server.WaitPost(() =>
        {
            var egg = entMan.SpawnEntity("WGXenoEggWild", map.GridCoords);
            var user = entMan.SpawnEntity("MobHuman", new MapCoordinates(map.MapCoords.Position + new Vector2(0, 5), map.MapId));
            var emptyCase = entMan.SpawnEntity("WGXenoEggStasisCase", map.GridCoords);
            var stasis = server.System<WGXenoEggStasisSystem>();
            sealedCase = stasis.Seal((emptyCase, entMan.GetComponent<WGXenoEggStasisCaseComponent>(emptyCase)), egg, user);

            failing = entMan.SpawnEntity("WGXenoEggStasisCaseSealed", new MapCoordinates(map.MapCoords.Position + new Vector2(10, 0), map.MapId));
            entMan.GetComponent<WGXenoEggStasisComponent>(failing).Grace = TimeSpan.FromSeconds(1);
            var containers = server.System<SharedContainerSystem>();
            containers.EmptyContainer(containers.GetContainer(failing, "cell_slot"));
        });

        await pair.RunSeconds(4);

        await server.WaitAssertion(() =>
        {
            Assert.That(sealedCase, Is.Not.Null, "A dormant wild egg should seal in.");
            Assert.That(entMan.EntityExists(sealedCase), "A powered case should keep its egg asleep.");
            Assert.That(entMan.GetComponent<WGXenoEggStasisComponent>(sealedCase!.Value).HatchAt, Is.Null);
            Assert.That(Count(entMan, "WGXenoEggWild"), Is.Zero, "The egg should go into the case.");

            Assert.That(entMan.EntityExists(failing), Is.False, "An unpowered case should hatch after its grace.");
            Assert.That(Count(entMan, "CMXenoParasite"), Is.EqualTo(1), "The egg should hatch a parasite.");
            Assert.That(Count(entMan, "WGXenoEggStasisCase"), Is.EqualTo(1), "An empty case should be left behind.");
        });

        await pair.CleanReturnAsync();
    }

    private static FixedPoint2 Damage(IEntityManager entMan, EntityUid uid)
    {
        return entMan.GetComponent<DamageableComponent>(uid).TotalDamage;
    }

    private static int Count(IEntityManager entMan, string prototype)
    {
        var count = 0;
        var query = entMan.AllEntityQueryEnumerator<MetaDataComponent>();
        while (query.MoveNext(out var uid, out var meta))
        {
            if (meta.EntityPrototype?.ID == prototype && !entMan.IsQueuedForDeletion(uid))
                count++;
        }

        return count;
    }
}

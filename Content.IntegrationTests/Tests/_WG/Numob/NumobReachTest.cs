using System.Numerics;
using Content.IntegrationTests.Tests._WG.CargoLoad;
using Content.Server._WG.Numob;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>A mob reaches any grid joined to its own through docks, however many ships away, and no loose grid.</summary>
[TestFixture]
[TestOf(typeof(NumobSystem))]
public sealed class NumobReachTest
{
    [Test]
    public async Task ReachRunsThroughDockedChainsTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var transforms = entMan.System<SharedTransformSystem>();

            // Ship, station and a ship beyond it in a row, docked end to end, and a loose grid apart.
            var ship = CargoDeck.Create(entMan, map, new Vector2(100f, 0f), 3);
            var station = CargoDeck.Create(entMan, map, new Vector2(100f, 3f), 3);
            var beyond = CargoDeck.Create(entMan, map, new Vector2(100f, 6f), 3);
            var loose = CargoDeck.Create(entMan, map, new Vector2(100f, 20f), 3);
            CargoDeck.Dock(entMan, CargoDeck.AddPort(entMan, ship, new Vector2(1.5f, 2.5f), 180f),
                CargoDeck.AddPort(entMan, station, new Vector2(1.5f, 0.5f), 0f));
            CargoDeck.Dock(entMan, CargoDeck.AddPort(entMan, station, new Vector2(0.5f, 2.5f), 180f),
                CargoDeck.AddPort(entMan, beyond, new Vector2(0.5f, 0.5f), 0f));

            var mob = entMan.SpawnEntity("MobCow", new EntityCoordinates(ship, new Vector2(0.5f, 0.5f)));
            entMan.EnsureComponent<NumobComponent>(mob);
            var ai = entMan.System<NumobSystem>();
            MapCoordinates On(EntityUid grid) => transforms.ToMapCoordinates(new EntityCoordinates(grid, new Vector2(1.5f, 1.5f)));

            var nav = entMan.System<MobNavigationSystem>();
            var destination = new EntityCoordinates(beyond, new Vector2(1.5f, 1.5f));
            var waypoint = nav.Waypoint(mob, destination, 1f);
            Assert.That(transforms.GetGrid(waypoint), Is.EqualTo(ship));
            Assert.That(waypoint.Position, Is.EqualTo(new Vector2(1.5f, 2.5f)));
            Assert.That(nav.TryNextGrid(ship, beyond, out var hop));
            Assert.That(hop, Is.EqualTo(station));
            Assert.That(nav.TryNextGrid(ship, loose, out _), Is.False);
            Assert.That(ai.CanMoveInSpace(mob), Is.False, "Precondition: a cow can't cross space.");
            Assert.Multiple(() =>
            {
                Assert.That(ai.CanReach(mob, On(station)), Is.True, "the docked station is out of reach");
                Assert.That(ai.CanReach(mob, On(beyond)), Is.True, "the ship docked beyond the station is out of reach");
                Assert.That(ai.CanReach(mob, On(loose)), Is.False, "a grid docked to nothing is in reach");
            });
        });

        await pair.CleanReturnAsync();
    }
}

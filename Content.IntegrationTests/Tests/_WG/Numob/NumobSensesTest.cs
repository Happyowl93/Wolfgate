using System.Numerics;
using Content.Server._WG.Numob;
using Content.Server.NPC.Systems;
using Content.Shared.Doors.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>
/// Doors opened by a friend stay quiet, and a squad member that strays far from its squad leaves it.
/// </summary>
[TestFixture]
[TestOf(typeof(MobSensesSystem))]
public sealed class NumobSensesTest
{
    // An NF mercenary, converted to the Mercenaries family: senses and a squad from the Soldier trait.
    private const string Mob = "MobMercenarySoldierPistol";
    private const string Door = "MetalDoor";

    [Test]
    public async Task FriendlyDoorIsQuietTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var doors = entMan.System<SharedDoorSystem>();
            var senses = entMan.System<MobSensesSystem>();

            var listener = Spawn(entMan, Mob, map.GridCoords, new Vector2(4f, 0f));
            Spawn(entMan, Mob, map.GridCoords, new Vector2(1f, 0f));
            var friendDoor = entMan.SpawnEntity(Door, map.GridCoords);
            var lonelyDoor = entMan.SpawnEntity(Door, map.GridCoords.Offset(new Vector2(8f, 0f)));

            doors.StartOpening(friendDoor);
            Assert.That(senses.TryGetAlert(listener, out _, out _), Is.False,
                "a door opened next to a squad mate alerted the mob");

            doors.StartOpening(lonelyDoor);
            Assert.That(senses.TryGetAlert(listener, out _, out var kind), Is.True,
                "a door opened with no one near it did not alert the mob");
            Assert.That(kind, Is.EqualTo(MobAlertKind.Quiet));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StrayMemberLeavesSquadTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        EntityUid lead = default;
        EntityUid stray = default;

        await server.WaitPost(() =>
        {
            lead = Spawn(server.EntMan, Mob, map.GridCoords, Vector2.Zero);
            // Both on the test map's one tile: a mob off it has no grid and so another home grid.
            stray = Spawn(server.EntMan, Mob, map.GridCoords, new Vector2(0.2f, 0f));
        });

        await pair.RunSeconds(3);
        await server.WaitAssertion(() =>
        {
            var squads = server.EntMan.System<MobSquadSystem>();
            Assert.That(squads.TryGetGroup(lead, out var group), Is.True, "the mob joined no squad");
            Assert.That(group!.Members, Does.Contain(stray), "two mobs side by side are in different squads");

            // Past twice the squad range from the first member.
            var range = server.EntMan.GetComponent<MobSquadComponent>(lead).SquadRange;
            var far = group.Members[0] == lead ? stray : lead;
            server.EntMan.System<SharedTransformSystem>()
                .SetCoordinates(far, map.GridCoords.Offset(new Vector2(range * 2f + 10f, 0f)));
        });

        await pair.RunSeconds(3);
        await server.WaitAssertion(() =>
        {
            var squads = server.EntMan.System<MobSquadSystem>();
            Assert.That(squads.TryGetGroup(lead, out var group), Is.True, "the mob lost its squad");
            Assert.That(group!.Members, Does.Not.Contain(stray), "the mob that strayed is still in the squad");
            Assert.That(squads.TryGetGroup(stray, out _), Is.True, "the mob that strayed joined no squad where it is");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Spawns a converted, awake mob at an offset from the coordinates.</summary>
    private static EntityUid Spawn(IEntityManager entMan, string proto, EntityCoordinates at, Vector2 offset)
    {
        var mob = entMan.SpawnEntity(proto, at.Offset(offset));
        var ai = entMan.EnsureComponent<NumobComponent>(mob);
        Assert.That(ai.Live, Is.True, "the mob did not activate");
        entMan.System<NPCSystem>().WakeNPC(mob);
        return mob;
    }
}

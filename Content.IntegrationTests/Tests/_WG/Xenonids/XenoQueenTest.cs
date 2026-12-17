#nullable enable
using Content.Server.Atmos.Components;
using Content.Shared.Atmos.Components;
using Content.Shared._WG.Xenonids;
using Content.Shared._WG.Xenonids.Eye;
using Content.Shared._WG.Xenonids.Gut;
using Content.Shared._WG.Xenonids.Hive;
using Content.Shared._WG.Xenonids.Plasma;
using Content.Shared._WG.Xenonids.Screech;
using Content.Shared._WG.Xenonids.SpitToggle;
using Content.Shared.Actions;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.StatusEffect;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

/// <summary>The queen and the command castes: hive queen registration, screech, spit toggle and the queen's eye.</summary>
[TestFixture]
public sealed class XenoQueenTest
{
    /// <summary>A queen spawned into a hive becomes the hive's queen.</summary>
    [Test]
    public async Task QueenBecomesHiveQueen()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var hives = entities.System<SharedXenoHiveSystem>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var hive = entities.SpawnEntity("CMXenoHive", MapCoordinates.Nullspace);
            var queen = entities.SpawnEntity("CMXenoQueen", map.GridCoords);
            hives.SetHive(queen, hive);

            Assert.That(entities.HasComponent<XenoGutComponent>(queen), Is.False);
            var action = entities.Spawn("ActionXenoScreech", MapCoordinates.Nullspace);
            Assert.That(entities.GetComponent<InstantActionComponent>(action).UseDelay, Is.EqualTo(TimeSpan.FromSeconds(90)));
            Assert.That(entities.HasComponent<XenoComponent>(queen), "A queen is a xeno.");
            Assert.That(entities.GetComponent<HiveComponent>(hive).CurrentQueen, Is.EqualTo(queen), "The queen should be the hive's queen.");
            Assert.That(entities.HasComponent<PressureImmunityComponent>(queen), "Pressure doesn't hurt the queen.");
            Assert.That(entities.GetComponent<MovedByPressureComponent>(queen).Enabled, Is.False, "Pressure doesn't throw the queen.");
            var king = entities.SpawnEntity("RMCXenoKing", map.GridCoords);
            Assert.That(entities.HasComponent<PressureImmunityComponent>(king), "Pressure doesn't hurt the king.");
            Assert.That(entities.GetComponent<MovedByPressureComponent>(king).Enabled, Is.False, "Pressure doesn't throw the king.");
            var drone = entities.SpawnEntity("CMXenoDrone", map.GridCoords);
            Assert.That(entities.HasComponent<PressureImmunityComponent>(drone), Is.False, "Other castes keep RMC's pressure rules.");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The king, hivelord and carrier prototypes spawn as xenos.</summary>
    [Test]
    public async Task CommandCastesSpawn()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            foreach (var id in new[] { "RMCXenoKing", "CMXenoHivelord", "CMXenoCarrier", "CMXenoHivelordDesigner", "RMCXenoCarrierEggsac" })
            {
                var ent = entities.SpawnEntity(id, map.GridCoords);
                Assert.That(entities.HasComponent<XenoComponent>(ent), $"{id} should be a xeno.");
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Both ranges share one count, excluding the dead, hidden hosts and parasites.</summary>
    [TestCase(1, 7.0)]
    [TestCase(2, 6.125)]
    [TestCase(6, 3.5)]
    public async Task ScreechScalesWithVisiblePeople(int people, double seconds)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            for (var x = -3; x <= 6; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            EntityUid Spawn(string id, int x) => entities.SpawnAttachedTo(id, new EntityCoordinates(map.Grid, x + 0.5f, 0.5f));
            var queen = Spawn("CMXenoQueen", 0);
            entities.EnsureComponent<XenoScreechComponent>(queen);
            var near = Spawn("MobHuman", 1);
            EntityUid far = default;
            for (var i = 1; i < people; i++)
                far = Spawn("MobHuman", 5);
            Spawn("WallSolid", -1);
            var hidden = Spawn("MobHuman", -2);
            var dead = Spawn("MobHuman", 2);
            entities.System<MobStateSystem>().ChangeMobState(dead, MobState.Dead);
            Spawn("CMXenoParasite", 3);
            var screech = new XenoScreechActionEvent { Performer = queen };
            entities.EventBus.RaiseLocalEvent(queen, screech);
            Assert.That(screech.Handled);
            var status = entities.System<StatusEffectsSystem>();
            Assert.That(status.HasStatusEffect(hidden, "Stun"), Is.False);
            Assert.That(status.HasStatusEffect(dead, "Stun"), Is.False);
            Assert.That(status.TryGetTime(near, "KnockedDown", out var closeTime));
            Assert.That(closeTime!.Value.Item2 - closeTime.Value.Item1, Is.EqualTo(TimeSpan.FromSeconds(seconds)));
            if (people > 1)
            {
                Assert.That(status.TryGetTime(far, "Stun", out var farTime));
                Assert.That(farTime!.Value.Item2 - farTime.Value.Item1, Is.EqualTo(TimeSpan.FromSeconds(6 * seconds / 7)));
            }
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A queen screeches, spends plasma, and toggles her spit between neurotoxin and acid.</summary>
    [Test]
    public async Task QueenScreechesAndTogglesSpit()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var hives = entities.System<SharedXenoHiveSystem>();
        var map = await pair.CreateTestMap();

        EntityUid queen = default;
        await server.WaitPost(() =>
        {
            var hive = entities.SpawnEntity("CMXenoHive", MapCoordinates.Nullspace);
            queen = entities.SpawnEntity("CMXenoQueen", map.GridCoords);
            hives.SetHive(queen, hive);

            // Maturing normally grants these.
            entities.EnsureComponent<XenoScreechComponent>(queen);
            entities.EnsureComponent<XenoToggleSpitComponent>(queen);
        });

        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var before = entities.GetComponent<XenoPlasmaComponent>(queen).Plasma;
            var screech = new XenoScreechActionEvent { Performer = queen };
            entities.EventBus.RaiseLocalEvent(queen, screech);
            Assert.That(screech.Handled, "The screech should go off.");
            Assert.That(entities.GetComponent<XenoPlasmaComponent>(queen).Plasma, Is.LessThan(before), "Screeching should spend plasma.");

            var toggle = new XenoSpitToggleActionEvent { Performer = queen };
            entities.EventBus.RaiseLocalEvent(queen, toggle);
            Assert.That(toggle.Handled, "Toggling the spit type should be handled.");
            Assert.That(entities.GetComponent<XenoToggleSpitComponent>(queen).UseAcid, Is.True);
        });

        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
    }

    /// <summary>The queen's eye action spawns an eye entity and a second use removes it.</summary>
    [Test]
    public async Task QueenEyeToggles()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var hives = entities.System<SharedXenoHiveSystem>();
        var map = await pair.CreateTestMap();

        EntityUid queen = default;
        await server.WaitPost(() =>
        {
            var hive = entities.SpawnEntity("CMXenoHive", MapCoordinates.Nullspace);
            queen = entities.SpawnEntity("CMXenoQueen", map.GridCoords);
            hives.SetHive(queen, hive);
        });

        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var open = new QueenEyeActionEvent { Performer = queen };
            entities.EventBus.RaiseLocalEvent(queen, open);
            var eye = entities.GetComponent<QueenEyeActionComponent>(queen).Eye;
            Assert.That(eye, Is.Not.Null, "The eye should be spawned.");
            Assert.That(entities.HasComponent<QueenEyeComponent>(eye!.Value));

            var close = new QueenEyeActionEvent { Performer = queen };
            entities.EventBus.RaiseLocalEvent(queen, close);
            Assert.That(entities.GetComponent<QueenEyeActionComponent>(queen).Eye, Is.Null, "A second use should close the eye.");
        });

        await pair.RunTicksSync(5);
        await pair.CleanReturnAsync();
    }
}

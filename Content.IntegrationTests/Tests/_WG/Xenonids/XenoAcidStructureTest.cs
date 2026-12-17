#nullable enable
using System.Linq;
using Content.Shared._WG.RMCCore.Actions;
using Content.Shared._WG.ShipAccess;
using Content.Shared._WG.Xenonids;
using Content.Shared._WG.Xenonids.Acid;
using Content.Shared._WG.Xenonids.Plasma;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Damage;
using Content.Shared.Station.Components;
using Content.Shared.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

/// <summary>A drone's corrosive acid melts station structures, furniture outside the structure base, and loose items.</summary>
[TestFixture]
public sealed class XenoAcidStructureTest
{
    /// <summary>Ship hardware rejects xenonids, including projectiles that outlive their shooter.</summary>
    [TestCase("GeneratorCRPinch")]
    [TestCase("GeneratorBasic")]
    [TestCase("ComputerShuttle")]
    [TestCase("WallSolid")]
    [TestCase("ShuttleWindow")]
    [TestCase("Thruster")]
    [TestCase("ThrusterLarge")]
    [TestCase("Gyroscope")]
    public async Task ProtectShipFixtures(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            entities.EnsureComponent<WGShipAccessComponent>(map.Grid);
            var drone = entities.SpawnAttachedTo("CMXenoDrone", map.GridCoords);
            var human = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var target = entities.SpawnAttachedTo(prototype, map.GridCoords);
            var spit = entities.SpawnAttachedTo("XenoChargedSpitProjectile", map.GridCoords);
            var blocker = entities.System<ActionBlockerSystem>();
            Assert.That(blocker.CanInteract(drone, target), Is.False);
            Assert.That(blocker.CanAttack(drone, target), Is.False);
            Assert.That(blocker.CanInteract(human, target));
            var acid = entities.System<SharedXenoAcidSystem>();
            Assert.That(acid.TryGetCorrodible(target, out _), Is.False);
            acid.ApplyAcid("XenoAcidStrong", XenoAcidStrength.Strong, target, 8, 0, TimeSpan.Zero);
            Assert.That(acid.IsMelted(target), Is.False);

            var damage = entities.System<DamageableSystem>();
            var hit = new DamageSpecifier { DamageDict = { ["Heat"] = 50 } };
            var body = entities.GetComponent<DamageableComponent>(target);
            damage.TryChangeDamage(target, hit, true, origin: drone);
            damage.TryChangeDamage(target, hit, true, tool: spit);
            Assert.That(body.TotalDamage.Float(), Is.Zero);
            damage.TryChangeDamage(target, hit, true, origin: human);
            Assert.That(body.TotalDamage.Float(), Is.Positive);
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>Fitting an engine protects an unregistered ship, including against acid applied before installation.</summary>
    [Test]
    public async Task ShipProtectionFollowsInstalledEngines()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var acid = entities.System<SharedXenoAcidSystem>();
        var blocker = entities.System<ActionBlockerSystem>();
        EntityUid wall = default, queen = default, engine = default;
        await server.WaitAssertion(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            for (var x = 1; x <= 5; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            EntityUid Spawn(string id, int x) => entities.SpawnAttachedTo(id, new EntityCoordinates(map.Grid, x + 0.5f, 0.5f));
            queen = Spawn("CMXenoQueen", 0);
            wall = Spawn("WallSolid", 1);
            Assert.That(acid.TryGetCorrodible(wall, out _));
            acid.ApplyAcid("XenoAcidNormal", XenoAcidStrength.Normal, wall, 8, 0, TimeSpan.Zero);
            Assert.That(acid.IsMelted(wall));

            engine = Spawn("Thruster", 2);
            Assert.That(blocker.CanAttack(queen, wall), Is.False);
            Assert.That(acid.TryGetCorrodible(wall, out _), Is.False);
            var console = Spawn("ComputerShuttle", 3);
            var attempt = new UserOpenActivatableUIAttemptEvent(queen, console);
            entities.EventBus.RaiseLocalEvent(queen, attempt);
            Assert.That(attempt.Cancelled, "The Queen cannot use a ship helm.");

            var door = Spawn("Airlock", 4);
            Assert.That(blocker.CanInteract(queen, door));
            Assert.That(blocker.CanAttack(queen, door));
            Assert.That(acid.TryGetCorrodible(door, out _));
            entities.System<DamageableSystem>().TryChangeDamage(door,
                new DamageSpecifier { DamageDict = { ["Slash"] = 10 } }, true, origin: queen);
            Assert.That(entities.GetComponent<DamageableComponent>(door).TotalDamage.Float(), Is.Positive);

            var crew = Spawn("MobHuman", 0);
            Assert.That(blocker.CanAttack(queen, crew));
            Assert.That(acid.TryGetCorrodible(Spawn("Wrench", 0), out _));
            Assert.That(entities.System<XenoSystem>().IsProtectedShipPart(Spawn("WallXenoResin", 5)), Is.False);
        });
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityExists(wall));
            Assert.That(acid.IsMelted(wall), Is.False);
            entities.DeleteEntity(engine);
            Assert.That(blocker.CanAttack(queen, wall));
            Assert.That(acid.TryGetCorrodible(wall, out _));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Both peers recognize an engine outside view and ignore it on a station.</summary>
    [Test]
    public async Task ShipProtectionMatchesClientPrediction()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var transforms = entities.System<SharedTransformSystem>();
        EntityUid drone = default, wall = default, engine = default;
        await server.WaitPost(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            for (var x = 1; x <= 40; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            drone = entities.SpawnAttachedTo("CMXenoDrone", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, drone);
            wall = entities.SpawnAttachedTo("WallSolid", new EntityCoordinates(map.Grid, 1.5f, 0.5f));
            engine = entities.SpawnAttachedTo("Thruster", new EntityCoordinates(map.Grid, 40.5f, 0.5f));
        });

        async Task CheckWall(bool canAttack)
        {
            await server.WaitAssertion(() =>
            {
                Assert.That(entities.System<ActionBlockerSystem>().CanAttack(drone, wall), Is.EqualTo(canAttack));
                Assert.That(entities.System<SharedXenoAcidSystem>().TryGetCorrodible(wall, out _), Is.EqualTo(canAttack));
                Assert.That(entities.System<XenoSystem>().IsProtectedShipPart(engine));
            });
            await pair.RunTicksSync(15);
            await pair.Client.WaitAssertion(() =>
            {
                var client = pair.Client.EntMan;
                var attacker = client.GetEntity(entities.GetNetEntity(drone));
                var target = client.GetEntity(entities.GetNetEntity(wall));
                Assert.That(client.System<ActionBlockerSystem>().CanAttack(attacker, target), Is.EqualTo(canAttack));
                Assert.That(client.System<SharedXenoAcidSystem>().TryGetCorrodible(target, out _), Is.EqualTo(canAttack));
            });
        }

        await CheckWall(false);
        await server.WaitPost(() => transforms.Unanchor(engine));
        await CheckWall(true);
        await server.WaitPost(() => transforms.AnchorEntity(engine));
        await CheckWall(false);
        await server.WaitPost(() => entities.EnsureComponent<StationMemberComponent>(map.Grid));
        await CheckWall(true);
        await server.WaitPost(() => entities.RemoveComponent<StationMemberComponent>(map.Grid));
        await CheckWall(false);
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }

    [TestCase("WallSolid")]
    [TestCase("Airlock")]
    [TestCase("Chair")]
    [TestCase("Wrench")]
    [TestCase("ClothingBackpack")]
    public async Task DroneAcidMeltsStructure(string targetProto)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();

        EntityUid drone = default, target = default;
        await server.WaitPost(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            target = entities.SpawnEntity(targetProto, new EntityCoordinates(map.Grid, 1.5f, 0.5f));
            drone = entities.SpawnEntity("CMXenoDrone", new EntityCoordinates(map.Grid, 0.5f, 0.5f));
        });
        await pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var plasma = entities.GetComponent<XenoPlasmaComponent>(drone);
            entities.System<XenoPlasmaSystem>().SetPlasma((drone, plasma), plasma.MaxPlasma);

            var action = entities.System<SharedRMCActionsSystem>().GetActionsWithEvent<XenoCorrosiveAcidEvent>(drone).First();
            var targetAction = entities.GetComponent<EntityTargetActionComponent>(action);
            Assert.That(entities.System<SharedActionsSystem>().ValidateEntityTarget(drone, target, (action, targetAction)),
                $"The acid action should accept an adjacent {targetProto}.");

            var proto = (XenoCorrosiveAcidEvent) targetAction.Event!;
            var ev = new XenoCorrosiveAcidEvent
            {
                Performer = drone,
                Target = target,
                Action = action,
                AcidId = proto.AcidId,
                Strength = proto.Strength,
                PlasmaCost = proto.PlasmaCost,
                Dps = proto.Dps,
                Time = TimeSpan.FromSeconds(1),
            };
            entities.EventBus.RaiseLocalEvent(drone, ev);
            Assert.That(ev.Handled, "The drone should start applying acid.");
        });

        // structures take 1 s to apply and may already be gone; anything else takes 4 s
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
            Assert.That(entities.Deleted(target) || entities.HasComponent<TimedCorrodingComponent>(target), "The acid should be on the target once applied."));

        await pair.RunSeconds(2);
        await server.WaitAssertion(() =>
            Assert.That(entities.Deleted(target), $"The acid should melt the {targetProto}."));

        await pair.CleanReturnAsync();
    }
}

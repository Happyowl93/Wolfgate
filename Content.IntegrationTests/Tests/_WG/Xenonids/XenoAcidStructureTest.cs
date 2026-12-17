#nullable enable
using System.Linq;
using Content.Shared._WG.RMCCore.Actions;
using Content.Shared._WG.Xenonids.Acid;
using Content.Shared._WG.Xenonids.Plasma;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Damage;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

/// <summary>A drone's corrosive acid melts station structures, furniture outside the structure base, and loose items.</summary>
[TestFixture]
public sealed class XenoAcidStructureTest
{
    /// <summary>Propulsion rejects xenonids, including projectiles that outlive their shooter.</summary>
    [TestCase("Thruster")]
    [TestCase("ThrusterLarge")]
    [TestCase("Gyroscope")]
    public async Task ProtectPropulsion(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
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

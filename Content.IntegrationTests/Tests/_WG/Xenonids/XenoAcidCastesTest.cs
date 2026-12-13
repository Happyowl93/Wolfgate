#nullable enable
using System.Linq;
using System.Numerics;
using Content.Shared._WG.RMCCore.Actions;
using Content.Shared._WG.Xenonids.Leap;
using Content.Shared._WG.Xenonids.Rest;
using Content.Shared._WG.Xenonids;
using Content.Shared._WG.Xenonids.Acid;
using Content.Shared._WG.Xenonids.Projectile.Spit.Charge;
using Content.Shared.Damage;
using Content.Shared.Projectiles;
using Robust.Shared.Map;
using Content.Shared._WG.Xenonids.Projectile.Spit;
using Content.Shared._WG.Xenonids.Plasma;
using Content.Shared._WG.RMCCore.Armor;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

[TestFixture]
public sealed class XenoAcidCastesTest
{
    /// <summary>Acid payloads share one coating, while paratoxin and point-blank barrage do nothing to machines.</summary>
    [Test]
    public async Task AcidPayloadsRespectChassisAndBarrageRange()
    {
        await using var pair = await PoolManager.GetServerClient();
        var ent = pair.Server.EntMan;
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var shooter = ent.SpawnAtPosition("RMCXenoDespoiler", map.GridCoords);
            void Hit(string id, float range, bool coats)
            {
                var coords = map.GridCoords.Offset(new Vector2(range, 0));
                var target = ent.SpawnAtPosition("MechGygax", coords);
                var shot = ent.SpawnAtPosition(id, map.GridCoords);
                ent.System<SharedTransformSystem>().SetCoordinates(shot, coords);
                ent.GetComponent<ProjectileComponent>(shot).Shooter = shooter;
                var ev = new ProjectileHitEvent(new DamageSpecifier(), target, shooter);
                ent.EventBus.RaiseLocalEvent(shot, ref ev);
                Assert.That(ent.HasComponent<WGMachineAcidComponent>(target), Is.EqualTo(coats), id);
                Assert.That(ent.HasComponent<UserAcidedComponent>(target), Is.False);
                ent.DeleteEntity(shot);
                ent.DeleteEntity(target);
            }

            Hit("WGParatoxinSpit", 4, false);
            Hit("WGBarrageSpit", 1, false);
            // Advancing two tiles cannot retroactively invalidate a four-tile shot.
            ent.System<SharedTransformSystem>().SetCoordinates(shooter, map.GridCoords.Offset(Vector2.UnitX * 2));
            Hit("WGBarrageSpit", 4, true);
            Hit("WGBarrageSpit", 7.8f, true);
            Hit("WGBarrageSpit", 9, false);
            Hit("WGPiercingSpit", 4, true);
            Hit("WGAcidDroplet", 4, true);
            Hit("WGAcidBlob", 4, true);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Despoiler splash can coat nearby vehicles without applying biological acid.</summary>
    [Test]
    public async Task OozingWoundsCoatsNearbyTank()
    {
        await using var pair = await PoolManager.GetServerClient();
        var ent = pair.Server.EntMan;
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var despoiler = ent.SpawnAtPosition("RMCXenoDespoiler", map.GridCoords);
            var tank = ent.SpawnAtPosition("VehicleTank", map.GridCoords.Offset(Vector2.UnitX));
            var action = ent.System<SharedRMCActionsSystem>().GetActionsWithEvent<WGOozingWoundsEvent>(despoiler).Single();
            var ooze = new WGOozingWoundsEvent { Performer = despoiler, Action = action };
            ent.EventBus.RaiseLocalEvent(despoiler, ooze);
            Assert.That(ooze.Handled);
            Assert.That(ent.HasComponent<WGMachineAcidComponent>(tank));
            Assert.That(ent.HasComponent<UserAcidedComponent>(tank), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A plasma shortage during the wind-up must not trigger a landing splash.</summary>
    [Test]
    public async Task UnpaidLeapNeverStarts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var ent = pair.Server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid xeno = default;
        EntityUid victim = default;
        await pair.Server.WaitAssertion(() =>
        {
            xeno = ent.SpawnAtPosition("RMCXenoDespoiler", map.GridCoords);
            victim = ent.SpawnAtPosition("MobHuman", map.GridCoords.Offset(Vector2.UnitY));
            var action = ent.System<SharedRMCActionsSystem>().GetActionsWithEvent<XenoLeapActionEvent>(xeno).Single();
            var leap = new XenoLeapActionEvent
            {
                Performer = xeno,
                Action = action,
                Target = map.GridCoords.Offset(Vector2.UnitX * 4),
            };
            ent.EventBus.RaiseLocalEvent(xeno, leap);
            Assert.That(leap.Handled);
            var plasma = ent.GetComponent<XenoPlasmaComponent>(xeno);
            ent.System<XenoPlasmaSystem>().SetPlasma((xeno, plasma), 0);
        });

        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(ent.HasComponent<XenoLeapingComponent>(xeno), Is.False);
            Assert.That(ent.HasComponent<UserAcidedComponent>(victim), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Repeated barrage hits and their splatter share the standard 24-second limit.</summary>
    [Test]
    public async Task BarrageDoesNotApplyTheSprayCombo()
    {
        await using var pair = await PoolManager.GetServerClient();
        var ent = pair.Server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid victim = default;
        await pair.Server.WaitAssertion(() =>
        {
            var origin = map.GridCoords.Offset(Vector2.UnitX * 4);
            var shooter = ent.SpawnAtPosition("RMCXenoDespoiler", origin);
            victim = ent.SpawnAtPosition("MobHuman", map.GridCoords);
            for (var i = 0; i < 7; i++)
            {
                var shot = ent.SpawnAtPosition("WGBarrageSpit", origin);
                ent.GetComponent<ProjectileComponent>(shot).Shooter = shooter;
                ent.System<SharedTransformSystem>().SetCoordinates(shot, map.GridCoords);
                var hit = new ProjectileHitEvent(new DamageSpecifier(), victim, shooter);
                ent.EventBus.RaiseLocalEvent(shot, ref hit);
                ent.DeleteEntity(shot);
            }
        });
        await pair.Server.WaitRunTicks(5);
        await pair.Server.WaitAssertion(() =>
        {
            var acid = ent.GetComponent<UserAcidedComponent>(victim);
            Assert.That(acid.Combo, Is.False);
            Assert.That(acid.ExpiresAt - acid.AppliedAt, Is.EqualTo(TimeSpan.FromSeconds(24)));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AcidReserveCostsArmorAndDespoilerIsTierThree()
    {
        await using var pair = await PoolManager.GetServerClient();
        var ent = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var despoiler = ent.SpawnEntity("WGXenoDespoilerWild", map.GridCoords);
            Assert.That(ent.GetComponent<XenoComponent>(despoiler).Tier, Is.EqualTo(3));
            var uid = ent.SpawnEntity("RMCXenoSpitterDissolver", map.GridCoords);
            var plasma = ent.GetComponent<XenoPlasmaComponent>(uid);
            ent.System<XenoPlasmaSystem>().SetPlasma((uid, plasma), plasma.MaxPlasma);
            var action = ent.System<SharedRMCActionsSystem>().GetActionsWithEvent<WGStoreAcidEvent>(uid).Single();
            ent.EnsureComponent<XenoRestingComponent>(uid);
            var resting = new WGStoreAcidEvent { Performer = uid, Action = action };
            ent.EventBus.RaiseLocalEvent(uid, resting);
            Assert.That(resting.Handled, Is.False);
            ent.RemoveComponent<XenoRestingComponent>(uid);
            var before = new CMGetArmorEvent(SlotFlags.NONE);
            ent.EventBus.RaiseLocalEvent(uid, ref before);
            for (var i = 0; i < 6; i++)
            {
                var store = new WGStoreAcidEvent { Performer = uid, Action = action };
                ent.EventBus.RaiseLocalEvent(uid, store);
                Assert.That(store.Handled, Is.EqualTo(i < 5));
            }
            var after = new CMGetArmorEvent(SlotFlags.NONE);
            ent.EventBus.RaiseLocalEvent(uid, ref after);
            Assert.That(before.XenoArmor - after.XenoArmor, Is.EqualTo(10));
        });

        await pair.CleanReturnAsync();
    }
}

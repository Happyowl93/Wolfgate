#nullable enable
using System.Numerics;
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
                var shot = ent.SpawnAtPosition(id, coords);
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
            Hit("WGBarrageSpit", 4, true);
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
            var ooze = new WGOozingWoundsEvent { Performer = despoiler };
            ent.EventBus.RaiseLocalEvent(despoiler, ooze);
            Assert.That(ooze.Handled);
            Assert.That(ent.HasComponent<WGMachineAcidComponent>(tank));
            Assert.That(ent.HasComponent<UserAcidedComponent>(tank), Is.False);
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
            var before = new CMGetArmorEvent(SlotFlags.NONE);
            ent.EventBus.RaiseLocalEvent(uid, ref before);
            for (var i = 0; i < 6; i++)
            {
                var store = new WGStoreAcidEvent { Performer = uid };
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

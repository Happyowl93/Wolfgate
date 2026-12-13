#nullable enable
using Content.Shared._WG.Xenonids;
using Content.Shared._WG.Xenonids.Projectile.Spit;
using Content.Shared._WG.Xenonids.Plasma;
using Content.Shared._WG.RMCCore.Armor;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

[TestFixture]
public sealed class XenoAcidCastesTest
{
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

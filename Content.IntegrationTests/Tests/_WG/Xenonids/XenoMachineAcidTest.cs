#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Pair;
using Content.Shared._WG.Liquids;
using Content.Shared._WG.Vehicles.Hardpoint;
using Content.Shared._WG.Xenonids.Acid;
using Content.Shared.Damage;
using Content.Shared.Mech.Components;
using Content.Shared.Projectiles;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

/// <summary>Charged spit and contact acid damage a chassis without dissolving it or stacking.</summary>
[TestFixture]
public sealed class XenoMachineAcidTest
{
    [TestCase("MechGygax")]
    [TestCase("VehicleTank")]
    public async Task ChargedSpitExpires(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid target = default;
        float start = 0;

        float Integrity() => entities.TryGetComponent<MechComponent>(target, out var mech)
            ? mech.Integrity.Float()
            : entities.GetComponent<HardpointIntegrityComponent>(target).Integrity;

        void Hit(string id)
        {
            var shot = entities.SpawnEntity(id, map.GridCoords);
            var ev = new ProjectileHitEvent(new DamageSpecifier(), target);
            entities.EventBus.RaiseLocalEvent(shot, ref ev);
            entities.DeleteEntity(shot);
        }

        await server.WaitAssertion(() =>
        {
            target = entities.SpawnEntity(prototype, map.GridCoords);
            start = Integrity();
            Hit("XenoSpitProjectile");
            Assert.That(entities.HasComponent<WGMachineAcidComponent>(target), Is.False);
            Assert.That(entities.GetComponent<WGCoatingComponent>(target).Visible.Impacts!.A.Z, Is.EqualTo(0.25f));
            Hit("XenoChargedSpitProjectile");
            Assert.That(entities.HasComponent<WGMachineAcidComponent>(target));
        });

        await pair.RunSeconds(4);
        await server.WaitAssertion(() =>
        {
            Assert.That(Integrity(), Is.LessThan(start));
            Hit("XenoChargedSpitProjectile");
        });

        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.HasComponent<WGMachineAcidComponent>(target), Is.False);
            Assert.That(entities.HasComponent<WGCoatingComponent>(target), Is.False);
            Assert.That(start - Integrity(), Is.EqualTo(prototype == "MechGygax" ? 25.2f : 36f).Within(0.1f));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Repeat shots deepen one local patch. Another side starts fresh on the same damage clock.</summary>
    [Test]
    public async Task TankSpitFollowsHull()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var pos = map.GridCoords;
        EntityUid tank = default;
        WGStain stain = default;
        WGStain Hit(Vector2 offset, string id = "XenoChargedSpitProjectile")
        {
            var shot = em.SpawnEntity(id, pos.Offset(offset));
            var hit = new ProjectileHitEvent(new DamageSpecifier(), tank);
            em.EventBus.RaiseLocalEvent(shot, ref hit);
            em.DeleteEntity(shot);
            return em.GetComponent<WGCoatingComponent>(tank).Visible;
        }

        await server.WaitAssertion(() =>
        {
            tank = em.SpawnEntity("VehicleTank", pos);
            var viewer = em.SpawnEntity("MobHuman", pos.Offset(new Vector2(3, 0)));
            server.PlayerMan.SetAttachedEntity(pair.Player!, viewer);
            var first = Hit(Vector2.UnitX);
            Assert.That(first.Finish, Is.EqualTo(WGFinish.Acid));
            Assert.That(first.Impacts!.A.X, Is.GreaterThan(0.7f));
            Assert.That(first.Impacts.A.Z, Is.EqualTo(0.25f));
            var acid = em.GetComponent<WGMachineAcidComponent>(tank);
            var next = acid.NextTick;

            server.System<SharedTransformSystem>().SetLocalRotation(tank, Angle.FromDegrees(90));
            var second = Hit(Vector2.UnitY);
            Assert.That(second.Seed, Is.EqualTo(first.Seed));
            Assert.That(second.Impacts!.A.Z, Is.EqualTo(0.5f));
            Assert.That(second.Impacts.B, Is.EqualTo(Vector3.Zero));
            for (var i = 0; i < 5; i++)
                Hit(Vector2.UnitY);
            stain = Hit(-Vector2.UnitY, "WGCorrosiveSpit");
            Assert.That(stain.Impacts!.A.Z, Is.EqualTo(1f));
            Assert.That(stain.Impacts.B.X, Is.LessThan(-0.7f));
            Assert.That(stain.Impacts.B.Z, Is.EqualTo(0.25f));
            Assert.That(stain.Impacts.C, Is.EqualTo(Vector3.Zero));
            Assert.That(em.GetComponent<WGMachineAcidComponent>(tank), Is.SameAs(acid));
            Assert.That(acid.NextTick, Is.EqualTo(next));
        });

        await pair.RunTicksSync(pair.SecondsToTicks(1));
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var hull = client.EntMan.GetEntity(em.GetNetEntity(tank));
            Assert.That(client.EntMan.GetComponent<WGCoatingComponent>(hull).Visible, Is.EqualTo(stain));
            client.System<Content.Client._WG.Liquids.WGCoatingVisualsSystem>().FrameUpdate(0f);
            Assert.That(client.System<Robust.Client.GameObjects.SpriteSystem>().HasPostShader(hull, "WGCoating"));
        });
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ContactAcidCanBeCleaned()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid mech = default;
        await server.WaitAssertion(() =>
        {
            mech = entities.SpawnEntity("MechGygax", map.GridCoords);
            var user = entities.SpawnEntity("MobHuman", map.GridCoords.Offset(Vector2.UnitX));
            server.System<SharedXenoAcidSystem>().ApplyAcid("XenoAcidNormal", XenoAcidStrength.Normal,
                mech, 8, 1, TimeSpan.FromSeconds(1));
            Assert.That(entities.HasComponent<TimedCorrodingComponent>(mech), Is.False);
            Assert.That(entities.HasComponent<Content.Shared._WG.Liquids.WGCoatingComponent>(mech));
            var verbs = server.System<SharedVerbSystem>().GetLocalVerbs(mech, user, typeof(Verb));
            var text = server.ResolveDependency<ILocalizationManager>().GetString("wg-xeno-machine-acid-clean");
            verbs.Single(verb => verb.Text == text).Act!.Invoke();
            Assert.That(entities.HasComponent<WGMachineAcidComponent>(mech));
        });

        await pair.RunSeconds(3);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.Deleted(mech), Is.False);
            Assert.That(entities.HasComponent<WGMachineAcidComponent>(mech), Is.False);
            Assert.That(entities.HasComponent<Content.Shared._WG.Liquids.WGCoatingComponent>(mech), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}

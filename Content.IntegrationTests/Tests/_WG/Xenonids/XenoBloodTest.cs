#nullable enable
using System.Numerics;
using Content.Shared.Decals;
using Content.Shared._WG.RMCCore.Gibbing;
using Content.Shared._WG.Xenonids.Construction.RecoveryNode;
using Content.Shared._WG.Xenonids.Hive;
using Content.Shared._WG.Xenonids.Rest;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

/// <summary>A hurt xeno splatters blood, a dead one splatters more, and a battered corpse gibs.</summary>
[TestFixture]
public sealed class XenoBloodTest
{
    private static readonly ProtoId<DamageGroupPrototype> BruteProto = "Brute";

    /// <summary>Vacuum and time off weeds cannot destroy a corpse.</summary>
    [TestCase("RMCXenoBoiler")]
    [TestCase("CMXenoLesserDrone")]
    public async Task VacuumLeavesAnIntactCorpse(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid xeno = default;
        await server.WaitPost(() => xeno = entities.SpawnAttachedTo(prototype, map.GridCoords));
        await pair.RunSeconds(48);
        var damage = 0f;
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityExists(xeno));
            Assert.That(entities.System<MobStateSystem>().IsDead(xeno));
            damage = entities.GetComponent<DamageableComponent>(xeno).TotalDamage.Float();
        });
        await pair.RunSeconds(5);
        await server.WaitAssertion(() =>
            Assert.That(entities.GetComponent<DamageableComponent>(xeno).TotalDamage.Float(), Is.EqualTo(damage)));
        await pair.CleanReturnAsync();
    }

    /// <summary>A recovery node cannot heal damage taken after its patient dies.</summary>
    [Test]
    public async Task PendingRecoverySkipsCorpse()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        var damage = entities.System<DamageableSystem>();
        EntityUid drone = default, node = default;
        await server.WaitPost(() =>
        {
            var hive = entities.SpawnEntity("CMXenoHive", MapCoordinates.Nullspace);
            var hives = entities.System<SharedXenoHiveSystem>();
            hives.SetHive(entities.SpawnAttachedTo("XenoHiveWeeds", map.GridCoords), hive);
            node = entities.SpawnAttachedTo("HiveRecoveryNodeXeno", map.GridCoords);
            hives.SetHive(node, hive);
            drone = entities.SpawnAttachedTo("CMXenoDrone", map.GridCoords);
            hives.SetHive(drone, hive);
            damage.TryChangeDamage(drone, new DamageSpecifier { DamageDict = { ["Blunt"] = 50 } }, true);
            entities.EnsureComponent<XenoRestingComponent>(drone);
        });
        await pair.RunTicksSync(3);
        var afterDeath = 0f;
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<RecoveryNodeComponent>(node).HealDoAfter, Is.Not.Null);
            damage.TryChangeDamage(drone, new DamageSpecifier { DamageDict = { ["Blunt"] = 400 } }, true);
            Assert.That(entities.System<MobStateSystem>().IsDead(drone));
            damage.TryChangeDamage(drone, new DamageSpecifier { DamageDict = { ["Blunt"] = 100 } }, true);
            afterDeath = entities.GetComponent<DamageableComponent>(drone).TotalDamage.Float();
        });
        await pair.RunSeconds(4);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.GetComponent<RecoveryNodeComponent>(node).HealDoAfter, Is.Null);
            Assert.That(entities.GetComponent<DamageableComponent>(drone).TotalDamage.Float(), Is.EqualTo(afterDeath));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HitsDeathAndGibsLeaveBlood()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var protoMan = server.ResolveDependency<IPrototypeManager>();
        var damageable = entities.System<DamageableSystem>();
        var mobState = entities.System<MobStateSystem>();
        var map = await pair.CreateTestMap();

        EntityUid drone = default;
        var pos = new Vector2(0.5f, 0.5f);
        // the range query only looks in one chunk; count every decal on the small test grid instead
        int Count()
        {
            var total = 0;
            foreach (var chunk in entities.GetComponent<DecalGridComponent>(map.Grid).ChunkCollection.ChunkCollection.Values)
                total += chunk.Decals.Count;
            return total;
        }

        await server.WaitPost(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            drone = entities.SpawnEntity("CMXenoDrone", new EntityCoordinates(map.Grid, pos));
            Assert.That(entities.HasComponent<RMCGibOnDeathComponent>(drone), Is.False);
        });
        await pair.RunTicksSync(5);

        var brute = new DamageSpecifier(protoMan.Index<DamageGroupPrototype>(BruteProto), 30);
        var start = 0;
        await server.WaitAssertion(() =>
        {
            start = Count();
            damageable.TryChangeDamage(drone, brute, true);
        });
        await pair.RunTicksSync(3);
        var afterHit = 0;
        await server.WaitAssertion(() =>
        {
            afterHit = Count();
            Assert.That(afterHit, Is.GreaterThan(start), "A hard hit leaves a blood splatter.");
            damageable.TryChangeDamage(drone, new DamageSpecifier(protoMan.Index<DamageGroupPrototype>(BruteProto), 700), true);
            Assert.That(mobState.IsDead(drone), "The drone dies.");
        });
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() =>
        {
            Assert.That(Count(), Is.GreaterThan(afterHit + 1), "Death leaves several splatters.");
            Assert.That(entities.EntityExists(drone), "A dead drone is a corpse, not gibs.");
            damageable.TryChangeDamage(drone, new DamageSpecifier { DamageDict = { ["Blunt"] = 300 } }, true);
        });
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityExists(drone), "Overkill and one more death threshold leave a recoverable corpse.");
            damageable.TryChangeDamage(drone, new DamageSpecifier { DamageDict = { ["Blunt"] = 300 } }, true);
        });
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.Deleted(drone), "Two more death thresholds of damage gib the corpse.");
        });

        await pair.CleanReturnAsync();
    }
}

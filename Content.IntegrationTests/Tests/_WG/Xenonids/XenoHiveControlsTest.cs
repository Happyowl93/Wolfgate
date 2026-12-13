#nullable enable
using Content.Shared._WG.Xenonids.Destrain;
using Content.Shared._WG.Xenonids.Evolution;
using Content.Shared.Follower;
using Content.Shared.Follower.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

[TestFixture]
public sealed class XenoHiveControlsTest
{
    [Test]
    public async Task StrainResetPreservesObserver()
    {
        await using var pair = await PoolManager.GetServerClient();
        var ent = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var strain = ent.SpawnEntity("RMCXenoRunnerAcider", map.GridCoords);
            var ghost = ent.SpawnEntity("MobObserver", map.GridCoords);
            var reset = ent.GetComponent<XenoDestrainComponent>(strain);
            Assert.That(reset.DestrainTo.Id, Is.EqualTo("CMXenoRunner"));
            var cooldown = reset.Cooldown;
            Assert.That(cooldown.TotalMinutes, Is.EqualTo(40));
            ent.System<FollowerSystem>().StartFollowingEntity(ghost, strain);
            var runner = ent.System<XenoEvolutionSystem>().DevolveInto(strain, reset.DestrainTo);
            Assert.That(ent.GetComponent<FollowerComponent>(ghost).Following, Is.EqualTo(runner));
        });

        await pair.CleanReturnAsync();
    }
}

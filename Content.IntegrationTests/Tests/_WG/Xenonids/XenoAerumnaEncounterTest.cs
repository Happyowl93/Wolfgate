#nullable enable
using Content.Server._WG.Xenonids.Hive;
using Content.Server._WG.Xenonids.Spoils;
using Content.Server._WG.Xenonids.Wild;
using Content.Shared._WG.Xenonids.Hive;
using Content.Shared._WG.Xenonids.Weeds;
using Robust.Shared.Maths;
using Robust.Shared.Map.Components;
using Robust.Shared.Map;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._WG.Xenonids;

[TestFixture]
public sealed class XenoAerumnaEncounterTest
{
    /// <summary>Deleting an entire map must not search its spatial index for replacement weed nodes.</summary>
    [Test]
    public async Task DeleteMapWithHiveWeeds()
    {
        await using var pair = await PoolManager.GetServerClient();
        var ent = pair.Server.EntMan;
        var map = await pair.CreateTestMap();
        var tiles = pair.Server.ResolveDependency<ITileDefinitionManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var maps = ent.System<SharedMapSystem>();
            var floor = new Tile(tiles["FloorSteel"].TileId);
            maps.SetTile(map.Grid, map.Grid.Comp, Vector2i.Zero, floor);
            maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(1, 0), floor);
            var hive = ent.SpawnEntity("CMXenoHive", MapCoordinates.Nullspace);
            var source = ent.SpawnEntity("XenoWeedsSource", new EntityCoordinates(map.Grid, 0.5f, 0.5f));
            var patch = ent.SpawnEntity("XenoWeeds", new EntityCoordinates(map.Grid, 1.5f, 0.5f));
            var hives = ent.System<SharedXenoHiveSystem>();
            hives.SetHive(source, hive);
            hives.SetHive(patch, hive);
            ent.System<SharedXenoWeedsSystem>().AssignSource(patch, source);
            Assert.That(ent.GetComponent<XenoWeedsComponent>(source).Spread, Does.Contain(patch));

            ent.DeleteEntity(map.MapUid);
            Assert.That(ent.Deleted(source), Is.True);
            Assert.That(ent.Deleted(patch), Is.True);
            ent.DeleteEntity(hive);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AuthorityWeedsAndSamples()
    {
        await using var pair = await PoolManager.GetServerClient();
        var ent = pair.Server.ResolveDependency<IEntityManager>();
        var map = await pair.CreateTestMap();
        var tiles = pair.Server.ResolveDependency<ITileDefinitionManager>();
        await pair.Server.WaitAssertion(() =>
        {
            var queen = ent.SpawnEntity("CMXenoQueen", map.GridCoords);
            var boss = ent.SpawnEntity("RMCXenoQueenBlood", map.GridCoords);
            var member = ent.SpawnEntity("CMXenoRunner", map.GridCoords);
            var hive = ent.System<SharedXenoHiveSystem>();
            var authority = ent.System<WGHiveAuthoritySystem>();
            Assert.That(authority.SetBanished(boss, member, true), Is.False);
            Assert.That(authority.SetBanished(queen, member, true), Is.True);
            Assert.That(hive.HasHive(member), Is.False);
            Assert.That(authority.SetBanished(queen, member, false), Is.True);
            Assert.That(hive.FromSameHive(queen, member), Is.True);

            var floor = new Tile(tiles["FloorSteel"].TileId);
            var maps = ent.System<SharedMapSystem>();
            for (var x = 0; x < 3; x++)
            {
                for (var y = 0; y < 2; y++)
                    maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), floor);
            }

            var first = ent.SpawnEntity("XenoWeedsSource", new EntityCoordinates(map.Grid, 0.5f, 0.5f));
            var second = ent.SpawnEntity("XenoWeedsSource", new EntityCoordinates(map.Grid, 1.5f, 0.5f));
            var patch = ent.SpawnEntity("XenoWeeds", new EntityCoordinates(map.Grid, 0.5f, 1.5f));
            hive.SetSameHive(queen, first);
            hive.SetSameHive(queen, second);
            hive.SetSameHive(queen, patch);
            ent.System<SharedXenoWeedsSystem>().AssignSource(patch, first);
            Assert.That(hive.FromSameHive(first, second), Is.True);
            Assert.That(ent.GetComponent<TransformComponent>(second).Anchored, Is.True);
            Assert.That(ent.GetComponent<XenoWeedsComponent>(second).IsSource, Is.True);
            ent.DeleteEntity(first);
            Assert.That(ent.GetComponent<XenoWeedsComponent>(patch).Source, Is.EqualTo(second));

            var foreign = ent.SpawnEntity("XenoWeedsSource", new EntityCoordinates(map.Grid, 2.5f, 0.5f));
            var otherHive = ent.SpawnEntity("CMXenoHive", MapCoordinates.Nullspace);
            hive.SetHive(foreign, otherHive);
            ent.DeleteEntity(second);
            Assert.That(ent.GetComponent<XenoWeedsComponent>(patch).Source, Is.Null);

            var blood = ent.SpawnEntity("WGXenoBloodSample", map.GridCoords);
            var plasma = ent.SpawnEntity("WGXenoPlasmaSample", map.GridCoords);
            Assert.That(ent.GetComponent<WGXenoHeartComponent>(blood).Points, Is.EqualTo(7500));
            Assert.That(ent.GetComponent<WGXenoHeartComponent>(plasma).Points, Is.EqualTo(15000));
            Assert.That(WGXenoTacticsSystem.ChooseAbility("CMXenoRunner", 4), Is.EqualTo("ActionXenoLeap"));
            Assert.That(WGXenoTacticsSystem.ChooseAbility("CMXenoSpitter", 1), Is.Null);
        });

        await pair.CleanReturnAsync();
    }
}

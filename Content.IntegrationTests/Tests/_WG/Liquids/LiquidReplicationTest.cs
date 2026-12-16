#nullable enable
using Content.IntegrationTests.Pair;
using Content.Server._WG.Liquids;
using Content.Shared._WG.Liquids;
using Content.Shared.Chemistry.Components;
using Content.Shared.Gravity;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._WG.Liquids;

/// <summary>A late arrival sees an existing pool and its final removal.</summary>
[TestFixture]
[TestOf(typeof(WGLiquidNetworkSystem))]
public sealed class LiquidReplicationTest
{
    [Test]
    public async Task FilledBeforeJoining()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();
        var maps = server.System<SharedMapSystem>();
        var tiles = server.ResolveDependency<ITileDefinitionManager>();
        var pools = server.System<WGBasinSystem>();
        var net = server.System<WGLiquidNetworkSystem>();
        var grid = map.Grid.Owner;
        var cell = Vector2i.Zero;
        var basin = new Tile(tiles["WGBasin"].TileId);
        EntityUid mob = default;
        await server.WaitAssertion(() =>
        {
            Content.IntegrationTests.Tests._WG.GroundCover.GroundCoverTest.LayOpenGround(pair, map.Grid);
            maps.SetTile(grid, map.Grid.Comp, cell, basin);
            var gravity = server.EntMan.EnsureComponent<GravityComponent>(grid);
            gravity.Enabled = true;
            gravity.Inherent = true;
            server.EntMan.Dirty(grid, gravity);
            var at = maps.GetTileRef(grid, map.Grid.Comp, cell);
            for (var n = 0; n < 8; n++)
            {
                pools.TryPour(at, new Solution("Water", 400));
                Assert.That(pools.Draw(grid, cell, 400)?.Volume.Float(), Is.EqualTo(400));
            }
            Assert.That(net.ActiveChunks, Is.Zero);
            pools.TryPour(at, new Solution("Water", 750));
            mob = server.EntMan.SpawnAttachedTo("MobHuman", maps.GridTileToLocal(grid, map.Grid.Comp, cell));
        });
        await pair.RunTicksSync(3);
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, mob));
        await pair.RunTicksSync(pair.SecondsToTicks(2));
        var local = client.EntMan.GetEntity(server.EntMan.GetNetEntity(grid));
        var swimmer = client.EntMan.GetEntity(server.EntMan.GetNetEntity(mob));
        await client.WaitAssertion(() =>
        {
            var water = client.System<WGLiquidSystem>();
            Assert.That(water.At(local, cell, basin).Depth, Is.EqualTo(0.75f));
            var transform = client.EntMan.GetComponent<TransformComponent>(swimmer);
            Assert.That(transform.ParentUid, Is.EqualTo(local));
            Assert.That(transform.LocalPosition.Floored(), Is.EqualTo(cell));
            Assert.That(client.System<SharedGravitySystem>().IsWeightless(swimmer), Is.False);
            Assert.That(water.Contact(swimmer).Depth, Is.EqualTo(0.75f));
        });
        await server.WaitAssertion(() =>
        {
            Assert.That(pools.Draw(grid, cell, 750)?.Volume.Float(), Is.EqualTo(750));
            Assert.That(net.ActiveChunks, Is.Zero);
        });
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        await client.WaitAssertion(() => Assert.That(client.System<WGLiquidSystem>().Contact(swimmer).Depth, Is.Zero));
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }
}

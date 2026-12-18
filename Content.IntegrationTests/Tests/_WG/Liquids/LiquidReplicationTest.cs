#nullable enable
using System;
using System.Linq;
using Robust.Client.Graphics;
using Robust.Shared.Timing;
using WGLiquidImmersionSystem = Content.Client._WG.Liquids.WGLiquidImmersionSystem;
using Content.IntegrationTests.Pair;
using Content.Shared.CCVar;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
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
    public async Task CoastAndSeabedShareOneLocalLoop()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var scene = await pair.CreateTestMap();
        var maps = server.System<SharedMapSystem>();
        var tiles = server.ResolveDependency<ITileDefinitionManager>();
        var cfg = client.ResolveDependency<IConfigurationManager>();
        var volume = 0f;
        var grid = scene.Grid;
        var cell = Vector2i.Zero;
        EntityUid diver = default;
        void Lay(string id) => maps.SetTile(grid, cell, new Tile(tiles[id].TileId));

        await client.WaitPost(() =>
        {
            volume = cfg.GetCVar(CCVars.AmbienceVolume);
            cfg.SetCVar(CCVars.AmbienceVolume, 1f);
        });
        await server.WaitPost(() =>
        {
            GroundCover.GroundCoverTest.LayOpenGround(pair, grid);
            Lay("WGBeachSand");
            var gravity = server.EntMan.EnsureComponent<GravityComponent>(grid);
            gravity.Enabled = gravity.Inherent = true;
            server.EntMan.Dirty(grid, gravity);
            diver = server.EntMan.SpawnAttachedTo("MobHuman", maps.GridTileToLocal(grid, grid.Comp, cell));
        });
        await pair.RunTicksSync(3);
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, diver));
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        var viewer = client.EntMan.GetEntity(server.EntMan.GetNetEntity(diver));
        EntityUid? loop = null;
        void Check(float depth, bool beach = false, bool dry = false)
        {
            var listener = client.System<WGLiquidImmersionSystem>();
            var view = listener.Sample(viewer);
            var visuals = client.System<Content.Client._WG.Liquids.WGLiquidNetworkSystem>();
            var owner = client.EntMan.GetComponent<TransformComponent>(viewer).GridUid!.Value;
            var localGrid = client.EntMan.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(owner);
            Assert.That(visuals.HasSurface((owner, localGrid), Vector2i.Zero), Is.EqualTo(!dry));
            Assert.That(view.Beach, Is.EqualTo(beach));
            Assert.That(view.Submerged, Is.EqualTo(depth));
            Assert.That(view.Darkness, Is.EqualTo(depth / 8f));
            var clips = client.EntMan.EntityQueryEnumerator<AudioComponent>();
            var count = 0;
            while (clips.MoveNext(out var uid, out var clip))
            {
                if (clip.FileName != "/Audio/_CE/Ambience/water.ogg")
                    continue;
                loop ??= uid;
                Assert.That(uid, Is.EqualTo(loop.Value));
                // HeadlessAudioManager shares one DummyAudioSource between every clip.
                Assert.That(listener.SurfOcclusion, Is.EqualTo(depth > 0f ? 6f : 0f));
                count++;
            }
            Assert.That(count, Is.EqualTo(dry ? 0 : 1));
        }

        await client.WaitAssertion(() => Check(0f, beach: true));
        await server.WaitPost(() => Lay("WGSeaShallows"));
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        await client.WaitAssertion(() => Check(0f));
        await server.WaitPost(() =>
        {
            server.EntMan.EnsureComponent<WGSwimBelowComponent>(grid);
            Lay("WGChannelBed");
        });
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        await client.WaitAssertion(() => Check(3f));
        await server.WaitPost(() => Lay("WGTrenchBed"));
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        await client.WaitAssertion(() => Check(8f));
        await server.WaitPost(() =>
        {
            server.EntMan.RemoveComponent<WGSwimBelowComponent>(grid);
            Lay("FloorSteel");
        });
        await pair.RunTicksSync(pair.SecondsToTicks(2));
        await client.WaitAssertion(() => Check(0f, dry: true));
        loop = null;
        await server.WaitPost(() => Lay("WGSeaShallows"));
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        await client.WaitAssertion(() => Check(0f));
        await client.WaitPost(() => cfg.SetCVar(CCVars.AmbienceVolume, volume));
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }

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
            var visuals = client.System<Content.Client._WG.Liquids.WGLiquidNetworkSystem>();
            var mapGrid = client.EntMan.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(local);
            Assert.That(visuals.HasSurface((local, mapGrid), Content.Shared._WG.GroundCover.WGSnowCover.ChunkOf(cell)), Is.True);
            Assert.That(water.At(local, cell, basin).Depth, Is.EqualTo(0.75f));
            var transform = client.EntMan.GetComponent<TransformComponent>(swimmer);
            Assert.That(transform.ParentUid, Is.EqualTo(local));
            Assert.That(transform.LocalPosition.Floored(), Is.EqualTo(cell));
            Assert.That(client.System<SharedGravitySystem>().IsWeightless(swimmer), Is.False);
            Assert.That(water.Contact(swimmer).Depth, Is.EqualTo(0.75f));
            var view = client.System<WGLiquidImmersionSystem>().Sample(swimmer);
            Assert.That(view.Feet, Is.EqualTo(0.75f));
            Assert.That(view.Sea, Is.False);
            Assert.That(view.Submerged, Is.Zero);
        });
        await server.WaitAssertion(() =>
        {
            Assert.That(pools.Draw(grid, cell, 750)?.Volume.Float(), Is.EqualTo(750));
            Assert.That(net.ActiveChunks, Is.Zero);
        });
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        await client.WaitAssertion(() =>
        {
            Assert.That(client.System<WGLiquidSystem>().Contact(swimmer).Depth, Is.Zero);
            var visuals = client.System<Content.Client._WG.Liquids.WGLiquidNetworkSystem>();
            var mapGrid = client.EntMan.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(local);
            Assert.That(visuals.HasSurface((local, mapGrid), Content.Shared._WG.GroundCover.WGSnowCover.ChunkOf(cell)), Is.False);
        });
        // A deep pool leaves a short trail in the replicated liquid colour only after exiting.
        var overlay = client.ResolveDependency<IOverlayManager>().GetOverlay<Content.Client._WG.Liquids.WGSplashOverlay>();
        var timing = client.ResolveDependency<IGameTiming>();
        async Task CheckDrips(bool expected, int seconds = 1)
        {
            await pair.RunTicksSync(pair.SecondsToTicks(seconds));
            await client.WaitAssertion(() =>
            {
                client.System<Content.Client._WG.Liquids.WGCoatingVisualsSystem>().FrameUpdate(0f);
                Assert.That(overlay.Drops.Any(drop => drop.Grid == local && drop.Tint == Color.Yellow &&
                    drop.Born > timing.CurTime - TimeSpan.FromSeconds(1)), Is.EqualTo(expected));
            });
        }

        await server.WaitPost(() => server.System<WGLiquidSystem>().SetColumn(map.Grid, cell,
            new WGLiquidColumn(1f, 0, Color.Yellow, false)));
        await CheckDrips(false);
        await server.WaitPost(() => server.System<WGLiquidSystem>().SetColumn(map.Grid, cell, default));
        await CheckDrips(true);
        await CheckDrips(false, 10);

        // Use every possible byte index, then replace the chunk with two equal columns.
        var chunk = new Vector2i(-1, 0);
        Vector2i Position(int i) => Content.Shared._WG.GroundCover.WGSnowCover.TileAt(chunk, (byte) i);
        WGLiquidColumn Column(int i) => new((i + 1) / 256f, 0, Color.Blue, false);
        await server.WaitPost(() =>
        {
            var water = server.System<WGLiquidSystem>();
            for (var i = 0; i < 256; i++)
                water.SetColumn(map.Grid, Position(i), Column(i));
        });
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        await client.WaitAssertion(() =>
        {
            var water = client.System<WGLiquidSystem>();
            for (var i = 0; i < 256; i++)
                Assert.That(water.At(local, Position(i), basin), Is.EqualTo(Column(i)));
        });
        await server.WaitPost(() =>
        {
            var water = server.System<WGLiquidSystem>();
            for (var i = 0; i < 256; i++)
                water.SetColumn(map.Grid, Position(i), i is 0 or 255 ? Column(7) : default);
        });
        await pair.RunTicksSync(pair.SecondsToTicks(1));
        await client.WaitAssertion(() =>
        {
            var water = client.System<WGLiquidSystem>();
            Assert.That(water.At(local, Position(0), basin), Is.EqualTo(Column(7)));
            Assert.That(water.At(local, Position(255), basin), Is.EqualTo(Column(7)));
            Assert.That(water.HasColumn(local, Position(7)), Is.False);
        });
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await pair.CleanReturnAsync();
    }
}

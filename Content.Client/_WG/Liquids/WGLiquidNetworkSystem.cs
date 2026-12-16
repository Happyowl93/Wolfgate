using Content.Shared._WG.GroundCover;
using Content.Shared._WG.Liquids;
using Robust.Shared.Map.Components;

namespace Content.Client._WG.Liquids;

/// <summary>Apply a replacement chunk, including clearing cells that have dried since the last snapshot.</summary>
public sealed partial class WGLiquidNetworkSystem : EntitySystem
{
    [Dependency] private WGLiquidSystem _liquids = default!;

    private readonly HashSet<NetEntity> _missing = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<WGLiquidChunkMessage>(OnSnapshot);
        SubscribeLocalEvent<GridStartupEvent>(OnGridStartup);
        SubscribeLocalEvent<WGLiquidSurfaceComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShutdown(Entity<WGLiquidSurfaceComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Columns.Count > 0 && _missing.Count < 1024)
            _missing.Add(GetNetEntity(ent));
    }

    private void OnSnapshot(WGLiquidChunkMessage message)
    {
        if (!TryGetEntity(message.Grid, out var uid) || !TryComp<MapGridComponent>(uid, out var grid))
        {
            if (message.Cells.Count > 0 && _missing.Count < 1024)
                _missing.Add(message.Grid);
            else
                _missing.Remove(message.Grid);
            return;
        }

        for (var i = 0; i < WGSnowCover.ChunkArea; i++)
        {
            var cell = WGSnowCover.TileAt(message.Chunk, i);
            _liquids.SetColumn((uid.Value, grid), cell, message.Cells.GetValueOrDefault((byte) i));
        }
    }

    /// <summary>A snapshot can arrive before its grid enters view. Retry only when that grid appears.</summary>
    private void OnGridStartup(GridStartupEvent args)
    {
        if (_missing.Count == 0)
            return;
        var grid = GetNetEntity(args.EntityUid);
        if (_missing.Remove(grid))
            RaiseNetworkEvent(new WGLiquidResyncMessage { Grid = grid });
    }
}

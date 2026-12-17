using Content.Shared._WG.GroundCover;
using Content.Shared._WG.Liquids;
using Robust.Shared.Map.Components;

namespace Content.Client._WG.Liquids;

/// <summary>Apply a replacement chunk, including clearing cells that have dried since the last snapshot.</summary>
public sealed partial class WGLiquidNetworkSystem : EntitySystem
{
    [Dependency] private WGLiquidSystem _liquids = default!;

    private readonly HashSet<NetEntity> _missing = new();
    private readonly Dictionary<EntityUid, Dictionary<Vector2i, Dictionary<byte, WGLiquidColumn>>> _received = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<WGLiquidChunkMessage>(OnSnapshot);
        SubscribeLocalEvent<GridStartupEvent>(OnGridStartup);
        SubscribeLocalEvent<WGLiquidSurfaceComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShutdown(Entity<WGLiquidSurfaceComponent> ent, ref ComponentShutdown args)
    {
        _received.Remove(ent.Owner);
        if (ent.Comp.Columns.Count > 0 && _missing.Count < 1024)
            _missing.Add(GetNetEntity(ent));
    }

    private void OnSnapshot(WGLiquidChunkMessage message)
    {
        if (!TryGetEntity(message.Grid, out var uid) || !TryComp<MapGridComponent>(uid, out var grid))
        {
            if (message.Cells.Count > 0 && _missing.Count < 1024)
                _missing.Add(message.Grid);
            return;
        }

        // Walk only the previous and current wet cells, even for a single drifting patch.
        var owner = uid.Value;
        if (!_received.TryGetValue(owner, out var chunks))
        {
            if (message.Cells.Count == 0)
                return;
            _received[owner] = chunks = new();
        }

        if (chunks.Remove(message.Chunk, out var previous))
        {
            foreach (var index in previous.Keys)
            {
                if (!message.Cells.ContainsKey(index))
                    _liquids.SetColumn((owner, grid), WGSnowCover.TileAt(message.Chunk, index), default);
            }
        }
        foreach (var (index, column) in message.Cells)
        {
            if (previous == null || previous.GetValueOrDefault(index) != column)
                _liquids.SetColumn((owner, grid), WGSnowCover.TileAt(message.Chunk, index), column);
        }
        if (message.Cells.Count != 0)
            chunks[message.Chunk] = message.Cells;
        else if (chunks.Count == 0)
            _received.Remove(owner);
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

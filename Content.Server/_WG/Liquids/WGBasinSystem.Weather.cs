using System.Linq;
using Content.Server._WG.EngineCompat;
using Content.Server._WG.GroundCover;
using Content.Shared._WG.Liquids;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Robust.Server.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._WG.Liquids;

public sealed partial class WGBasinSystem
{
    [Dependency] private WGGroundCoverSystem _weather = default!;
    [Dependency] private WGGridSplitOriginSystem _splits = default!;
    [Dependency] private IGameTiming _time = default!;
    private TimeSpan _rainAt;

    private void InitializeWeather()
    {
        SubscribeLocalEvent<TileChangedEvent>(OnBed);
        SubscribeLocalEvent<WGBasinGridComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<PostGridSplitEvent>(OnSplit);
    }

    private void OnShutdown(Entity<WGBasinGridComponent> ent, ref ComponentShutdown ev)
    {
        _rebuild.Remove(ent);
        foreach (var basin in new HashSet<WGBasin>(ent.Comp.Cells.Values))
        {
            if (!TerminatingOrDeleted(basin.Holder))
                QueueDel(basin.Holder);
        }
    }

    private void OnBed(ref TileChangedEvent ev)
    {
        var uid = ev.Entity.Owner;
        if (TerminatingOrDeleted(uid))
            return;
        TryComp<WGBasinGridComponent>(uid, out var state);
        foreach (var change in ev.Changes)
        {
            if (_turf.GetContentTileDefinition(change.NewTile).WGBasinDepth > 0)
            {
                state ??= EnsureComp<WGBasinGridComponent>(uid);
                state.Beds.Add(change.GridIndices);
            }
            else
                state?.Beds.Remove(change.GridIndices);
        }
    }

    /// <summary>Collect rain only on known recessed floor. A full outdoor pool sheds further rain.</summary>
    private void UpdateRain()
    {
        if (_time.CurTime < _rainAt)
            return;
        _rainAt = _time.CurTime + TimeSpan.FromSeconds(5);
        var grids = EntityQueryEnumerator<WGBasinGridComponent, MapGridComponent>();
        while (grids.MoveNext(out var uid, out var state, out var grid))
        {
            if (state.Beds.Count == 0 || Transform(uid).MapUid is not { } map || _rebuild.Contains(uid))
                continue;
            var rain = _weather.GetPrecipitation(map).Rain;
            if (rain <= 0)
                continue;
            CollectRain((uid, grid), state, rain);
        }
    }

    /// <summary>Batch all exposed cells of one connected bed into one chemical update.</summary>
    public void CollectRain(Entity<MapGridComponent> grid, WGBasinGridComponent state, float intensity)
    {
        var wet = new Dictionary<WGBasin, int>();
        foreach (var cell in state.Beds.ToArray())
        {
            if (Bed(grid.Comp, cell) <= 0 || !_weather.IsOpen(grid, cell))
                continue;
            if (!state.Cells.TryGetValue(cell, out var basin))
                basin = Discover(grid, state, cell);
            wet[basin] = wet.GetValueOrDefault(basin) + 1;
        }

        foreach (var (basin, area) in wet)
        {
            var volume = FixedPoint2.Min(basin.Capacity - basin.Mix.Volume, FixedPoint2.New(area * intensity * 5f));
            if (volume > 0)
                _solutions.ForceAddSolution(basin.Holder, new Solution("Water", volume));
            Settle(grid, state, basin);
        }
    }

    /// <summary>Transfer the detached columns before normal tile-change reconciliation displaces their share.</summary>
    private void OnSplit(ref PostGridSplitEvent args)
    {
        if (!TryComp<WGBasinGridComponent>(args.OldGrid, out var old) || old.Cells.Count == 0 ||
            !TryComp<MapGridComponent>(args.Grid, out var part))
            return;
        var origin = _splits.SplitOffset(args.OldGrid, args.Grid);
        var moved = new Dictionary<WGBasin, List<Vector2i>>();
        foreach (var tile in _map.GetAllTiles(args.Grid, part))
        {
            var cell = tile.GridIndices;
            if (!old.Cells.TryGetValue(cell + origin, out var source) || Bed(part, cell) <= 0)
                continue;
            if (!moved.TryGetValue(source, out var cells))
                moved[source] = cells = new List<Vector2i>();
            cells.Add(cell);
        }

        foreach (var (basin, cells) in moved)
        {
            var level = WGBasinLevel.Surface(basin.Beds.Values, basin.Mix.Volume);
            foreach (var cell in cells)
            {
                var oldCell = cell + origin;
                var depth = basin.Beds[oldCell];
                var amount = FixedPoint2.Min(basin.Mix.Volume, FixedPoint2.New(Math.Max(0, depth + 1000f * level)));
                if (basin.Beds.Count == 1)
                    amount = basin.Mix.Volume;
                if (amount > 0)
                    TryPour(_map.GetTileRef(args.Grid, part, cell), basin.Mix.SplitSolution(amount));
                basin.Beds.Remove(oldCell);
                old.Beds.Remove(oldCell);
                if (TryComp<MapGridComponent>(args.OldGrid, out var grid))
                    _liquids.SetColumn((args.OldGrid, grid), oldCell, default);
            }
            _rebuild.Add(args.OldGrid);
        }
    }
}

using System.Linq;
using Content.Server._WG.EngineCompat;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._WG.Liquids;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Maps;
using Robust.Server.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._WG.Liquids;

/// <summary>Fresh water trapped inside a hull, measured in reagent units.</summary>
[RegisterComponent]
public sealed partial class WGFloodComponent : Component
{
    internal readonly Dictionary<Vector2i, FixedPoint2> Water = new();
    internal readonly HashSet<Vector2i> Exposed = new();
    internal readonly Queue<Vector2i> Frontier = new();
    internal readonly HashSet<Vector2i> Deck = new();
    internal readonly HashSet<Vector2i> Edges = new();
    internal readonly HashSet<Vector2i> Passages = new();
    internal readonly HashSet<Vector2i> Queued = new();
    internal readonly HashSet<Vector2i> Changes = new();
    internal readonly Queue<Vector2i> Pending = new();
    internal readonly Dictionary<Vector2i, DrainSearch> Drains = new();
    internal bool Reindex = true;
    internal bool Rebuild;
    internal bool Afloat;
    internal float Flooded;
    internal int OverloadedSteps;
}

/// <summary>A bounded breadth-first search continues from its last wet cell between pump strokes.</summary>
internal sealed class DrainSearch
{
    internal readonly Queue<Vector2i> Pending = new();
    internal readonly HashSet<Vector2i> Seen = new();
}

/// <summary>Doors and holes wake a hull. Only open routes to the sea admit water.</summary>
public sealed partial class WGFloodSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _air = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private WGLiquidSystem _liquids = default!;
    [Dependency] private WGGridSplitOriginSystem _splits = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private IGameTiming _time = default!;

    private static readonly Color FloodTint = Color.FromHex("#337790");
    private static readonly Vector2i[] Sides = { Vector2i.Up, Vector2i.Right, Vector2i.Down, Vector2i.Left };
    private readonly HashSet<EntityUid> _active = new();
    private readonly List<EntityUid> _work = new();
    private int _first;
    private TimeSpan _next;

    /// <summary>Number of hulls with pending work.</summary>
    public int Active => _active.Count;

    public override void Initialize()
    {
        base.Initialize();
        InitializeHullContact();
        SubscribeLocalEvent<AirtightChanged>(OnSeal);
        SubscribeLocalEvent<WGFloodComponent, TileChangedEvent>(OnFloor);
        SubscribeLocalEvent<WGFloodComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<PostGridSplitEvent>(OnSplit);
    }

    private void OnShutdown(Entity<WGFloodComponent> ent, ref ComponentShutdown args)
    {
        _active.Remove(ent);
    }

    private void OnSeal(ref AirtightChanged ev)
    {
        if (!TryComp<WGFloodComponent>(ev.Position.Grid, out var state))
            return;

        state.Changes.Add(ev.Position.Tile);
        Wake(ev.Position.Grid);
    }

    private void OnFloor(Entity<WGFloodComponent> ent, ref TileChangedEvent ev)
    {
        foreach (var change in ev.Changes)
        {
            ent.Comp.Changes.Add(change.GridIndices);
            foreach (var dir in Sides)
                ent.Comp.Changes.Add(change.GridIndices + dir);
        }
        _contacts.Add(ent.Owner);
        Wake(ent);
    }

    private void OnSplit(ref PostGridSplitEvent args)
    {
        if (!TryComp<WGFloodComponent>(args.OldGrid, out var old) ||
            !TryComp<MapGridComponent>(args.Grid, out var grid))
            return;
        var offset = _splits.SplitOffset(args.OldGrid, args.Grid);
        var next = EnsureComp<WGFloodComponent>(args.Grid);
        foreach (var tile in _map.GetAllTiles(args.Grid, grid))
        {
            if (tile.Tile.IsEmpty || !old.Water.Remove(tile.GridIndices + offset, out var volume))
                continue;
            Set((args.Grid, grid), next, tile.GridIndices, volume);
            if (TryComp<MapGridComponent>(args.OldGrid, out var source))
                _liquids.SetColumn((args.OldGrid, source), tile.GridIndices + offset, default);
        }
        next.Reindex = old.Reindex = true;
        _contacts.Add(args.Grid);
        _contacts.Add(args.OldGrid);
        Wake(args.Grid);
        Wake(args.OldGrid);
    }

    /// <summary>Request a new connectivity pass after a dive, breach or repair.</summary>
    public void Wake(EntityUid grid)
    {
        if (TerminatingOrDeleted(grid))
            return;
        var state = EnsureComp<WGFloodComponent>(grid);
        state.Rebuild = true;
        state.Drains.Clear();
        _active.Add(grid);
    }

    private void Set(Entity<MapGridComponent> grid, WGFloodComponent state, Vector2i at, FixedPoint2 volume)
    {
        if (state.Deck.Contains(at))
            state.Flooded += (volume - state.Water.GetValueOrDefault(at)).Float() / 1000f;
        if (volume <= 0)
            state.Water.Remove(at);
        else
            state.Water[at] = volume;
        var depth = volume.Float() / 1000f;
        _liquids.SetColumn(grid, at, volume <= 0 ? default : new WGLiquidColumn(depth, depth, FloodTint, false));
    }

    private bool Open(Entity<MapGridComponent> grid, Vector2i at)
    {
        return _map.TryGetTile(grid.Comp, at, out var tile) && !tile.IsEmpty &&
               !_air.IsTileAirBlocked(grid, at, mapGridComp: grid.Comp);
    }

    /// <summary>Drain only the connected compartment. An unsealed hull takes water back in.</summary>
    public Solution? Pump(EntityUid uid, Vector2i start, FixedPoint2 amount)
    {
        var taken = Drain(uid, start, amount);
        return taken > 0 ? new Solution("Water", taken) { Temperature = 285.15f } : null;
    }

    /// <summary>Bilge pumps discharge directly overboard without creating a chemical container.</summary>
    internal FixedPoint2 Drain(EntityUid uid, Vector2i start, FixedPoint2 amount)
    {
        if (amount <= 0 || !TryComp<WGFloodComponent>(uid, out var state) || state.Water.Count == 0 ||
            !TryComp<MapGridComponent>(uid, out var grid))
            return FixedPoint2.Zero;
        if (!state.Drains.TryGetValue(start, out var search))
        {
            // Moving janicarts must not retain a search for every tile they cross.
            if (state.Drains.Count >= 32)
                state.Drains.Clear();
            state.Drains[start] = search = new DrainSearch();
            search.Pending.Enqueue(start);
            search.Seen.Add(start);
        }

        var taken = FixedPoint2.Zero;
        var budget = 256;
        while (budget-- > 0 && taken < amount && search.Pending.TryPeek(out var at))
        {
            if (!Open((uid, grid), at))
            {
                search.Pending.Dequeue();
                continue;
            }

            if (state.Water.TryGetValue(at, out var water))
            {
                var portion = FixedPoint2.Min(water, amount - taken);
                Set((uid, grid), state, at, water - portion);
                taken += portion;
                if (state.Exposed.Contains(at) && state.Queued.Add(at))
                {
                    state.Frontier.Enqueue(at);
                    _active.Add(uid);
                }
                if (portion < water)
                    break;
            }

            search.Pending.Dequeue();
            foreach (var dir in Sides)
            {
                if (search.Seen.Add(at + dir))
                    search.Pending.Enqueue(at + dir);
            }
        }

        if (state.Water.Count == 0)
            state.Drains.Clear();
        else if (search.Pending.Count == 0)
            state.Drains.Remove(start);
        return taken;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if ((_active.Count == 0 && _contacts.Count == 0) || _time.CurTime < _next)
            return;
        _next = _time.CurTime + TimeSpan.FromSeconds(0.5);
        Step();
    }

    /// <summary>Snapshot new hulls once. Repairs update only the affected cells and their neighbours.</summary>
    private void Rebuild(Entity<MapGridComponent> grid, WGFloodComponent state)
    {
        state.Rebuild = false;
        state.Frontier.Clear();
        state.Queued.Clear();
        state.Exposed.Clear();
        if (state.Reindex)
        {
            state.Deck.Clear();
            state.Passages.Clear();
            state.Edges.Clear();
            state.Pending.Clear();
            state.Flooded = 0f;
            foreach (var at in state.Water.Keys.ToArray())
            {
                if (!_map.TryGetTile(grid.Comp, at, out var tile) || tile.IsEmpty)
                    Set(grid, state, at, 0);
            }
            foreach (var floor in _map.GetAllTiles(grid, grid.Comp))
            {
                if (!floor.Tile.IsEmpty)
                    state.Pending.Enqueue(floor.GridIndices);
            }
            state.Reindex = false;
        }
        else
        {
            foreach (var at in state.Changes)
                state.Pending.Enqueue(at);
        }
        state.Changes.Clear();
    }

    private static void Expose(WGFloodComponent state, Vector2i at)
    {
        if (!state.Exposed.Add(at))
            return;
        state.Queued.Add(at);
        state.Frontier.Enqueue(at);
    }

    private void IndexCell(Entity<MapGridComponent> grid, WGFloodComponent state, Vector2i at)
    {
        var filled = state.Water.GetValueOrDefault(at).Float() / 1000f;
        var exists = _map.TryGetTile(grid.Comp, at, out var tile) && !tile.IsEmpty;
        var basin = exists && _turf.GetContentTileDefinition(tile).WGBasinDepth > 0;
        var open = exists && !_air.IsTileAirBlocked(grid, at, mapGridComp: grid.Comp);
        state.Edges.Remove(at);
        if (!open || basin)
        {
            if (state.Deck.Remove(at))
                state.Flooded -= filled;
            if (filled > 0 && (!exists || basin))
            {
                state.Water.Remove(at);
                if (!basin || _liquids.At(grid.Owner, at, tile).Flood)
                    _liquids.SetColumn(grid, at, default);
            }
        }

        // Floodwater can cross a recessed floor without replacing its chemical contents.
        if (open && basin)
            state.Passages.Add(at);
        else
            state.Passages.Remove(at);
        if (!open)
            return;
        if (!basin && state.Deck.Add(at))
            state.Flooded += filled;
        foreach (var dir in Sides)
        {
            if (_map.TryGetTile(grid.Comp, at + dir, out var adjacent) && !adjacent.IsEmpty)
                continue;
            state.Edges.Add(at);
            break;
        }
    }

    /// <summary>Advance the flood front with a global cell budget. A full or sealed hull sleeps.</summary>
    public void Step()
    {
        CheckContacts();
        _work.Clear();
        _work.AddRange(_active);
        var budget = 64;
        var indexing = 1024;
        for (var i = 0; i < _work.Count; i++)
        {
            var uid = _work[(_first + i) % _work.Count];
            if (!TryComp<WGFloodComponent>(uid, out var state) || !TryComp<MapGridComponent>(uid, out var grid) ||
                TerminatingOrDeleted(uid))
            {
                _active.Remove(uid);
                continue;
            }
            var rebuild = state.Rebuild;
            if (rebuild)
                Rebuild((uid, grid), state);

            var remaining = _work.Count - i;
            var indexCells = Math.Min(state.Pending.Count, (indexing + remaining - 1) / remaining);
            indexing -= indexCells;
            for (var j = 0; j < indexCells; j++)
                IndexCell((uid, grid), state, state.Pending.Dequeue());
            if (state.Pending.Count != 0)
                continue;

            if ((rebuild || indexCells > 0) && (state.Afloat || IsBelow(uid)))
            {
                foreach (var edge in state.Edges)
                    Expose(state, edge);
            }

            var cells = Math.Min(state.Frontier.Count, (budget + remaining - 1) / remaining);
            budget -= cells;
            for (var j = 0; j < cells; j++)
            {
                var at = state.Frontier.Dequeue();
                if (state.Deck.Contains(at))
                {
                    var current = state.Water.GetValueOrDefault(at);
                    var volume = FixedPoint2.Min(1000, current + 250);
                    if (volume != current)
                        Set((uid, grid), state, at, volume);
                    if (volume < 1000)
                        state.Frontier.Enqueue(at);
                    else
                        state.Queued.Remove(at);
                }
                else
                    state.Queued.Remove(at);

                foreach (var dir in Sides)
                {
                    var next = at + dir;
                    if (state.Deck.Contains(next) || state.Passages.Contains(next))
                        Expose(state, next);
                }
            }
            if (!CheckBuoyancy((uid, grid), state) && state.Frontier.Count == 0)
                _active.Remove(uid);
        }
        if (_work.Count > 0)
            _first = (_first + 1) % _work.Count;
    }
}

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

/// <summary>Liquid trapped inside a hull, measured in reagent units.</summary>
[RegisterComponent]
public sealed partial class WGFloodComponent : Component
{
    internal string Reagent = "Water";
    internal Color Tint;
    internal readonly Dictionary<Vector2i, FixedPoint2> Water = new();
    internal readonly Dictionary<Vector2i, Vector2i> Supply = new();
    internal readonly List<Vector2i> Reroute = new();
    internal int Invalidated;
    internal bool Admitting;
    internal readonly Queue<Vector2i> Frontier = new();
    internal readonly HashSet<Vector2i> Deck = new();
    internal readonly HashSet<Vector2i> Edges = new();
    internal readonly HashSet<Vector2i> Passages = new();
    internal readonly HashSet<Vector2i> Queued = new();
    internal readonly HashSet<Vector2i> Changes = new();
    internal readonly Queue<Vector2i> Pending = new();
    internal readonly Dictionary<Vector2i, DrainSearch> Drains = new();
    internal bool Reindex = true;
    internal bool InitialIndex;
    internal bool Rebuild;
    internal bool Afloat;
    internal float Flooded;
    internal int OverloadedSteps;
}

/// <summary>A bounded breadth-first search continues from its last wet cell between pump strokes.</summary>
internal sealed class DrainSearch
{
    internal readonly Queue<Vector2i> Pending = new();
    internal readonly List<Vector2i> Cells = new();
    internal readonly Queue<Vector2i> Refilled = new();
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
        next.Reagent = old.Reagent;
        next.Tint = old.Tint;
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
        var wasWet = state.Water.ContainsKey(at);
        if (state.Deck.Contains(at))
            state.Flooded += (volume - state.Water.GetValueOrDefault(at)).Float() / 1000f;
        if (volume <= 0)
            state.Water.Remove(at);
        else
            state.Water[at] = volume;
        if (volume > 0 && state.Drains.TryGetValue(at, out var search) && !wasWet)
            search.Refilled.Enqueue(at);
        var depth = volume.Float() / 1000f;
        _liquids.SetColumn(grid, at, volume <= 0 ? default : new WGLiquidColumn(depth, depth, state.Tint, false));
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
        return taken > 0 ? new Solution(Comp<WGFloodComponent>(uid).Reagent, taken) { Temperature = 285.15f } : null;
    }

    /// <summary>Bilge pumps discharge directly overboard without creating a chemical container.</summary>
    internal FixedPoint2 Drain(EntityUid uid, Vector2i start, FixedPoint2 amount)
    {
        if (amount <= 0 || !TryComp<WGFloodComponent>(uid, out var state) || state.Water.Count == 0 ||
            !TryComp<MapGridComponent>(uid, out var grid))
            return FixedPoint2.Zero;
        if (!state.Drains.TryGetValue(start, out var search))
        {
            if (!Open((uid, grid), start))
                return FixedPoint2.Zero;
            state.Drains[start] = search = new DrainSearch();
            search.Cells.Add(start);
            search.Pending.Enqueue(start);
        }

        var taken = FixedPoint2.Zero;
        var budget = 256;
        while (budget-- > 0 && taken < amount)
        {
            var explore = search.Pending.Count > 0;
            var queue = explore ? search.Pending : search.Refilled;
            if (!queue.TryPeek(out var at))
                break;
            if (state.Water.TryGetValue(at, out var water))
            {
                var portion = FixedPoint2.Min(water, amount - taken);
                Set((uid, grid), state, at, water - portion);
                taken += portion;
                if (state.Supply.ContainsKey(at) && state.Queued.Add(at))
                {
                    state.Frontier.Enqueue(at);
                    _active.Add(uid);
                }
                if (portion < water)
                    break;
            }

            queue.Dequeue();
            if (!explore)
                continue;
            foreach (var dir in Sides)
            {
                var next = at + dir;
                if (state.Drains.TryGetValue(next, out var other))
                {
                    if (other != search)
                        search = Join(state, search, other);
                    continue;
                }
                if (!Open((uid, grid), next))
                    continue;

                state.Drains[next] = search;
                search.Cells.Add(next);
                search.Pending.Enqueue(next);
            }
        }

        if (state.Water.Count == 0)
            state.Drains.Clear();
        return taken;
    }

    /// <summary>Two pumps reached the same room. Relabel the smaller search and keep both queues.</summary>
    private static DrainSearch Join(WGFloodComponent state, DrainSearch a, DrainSearch b)
    {
        if (a.Cells.Count < b.Cells.Count)
            (a, b) = (b, a);
        foreach (var cell in b.Cells)
            state.Drains[cell] = a;
        a.Cells.AddRange(b.Cells);
        foreach (var cell in b.Pending)
            a.Pending.Enqueue(cell);
        foreach (var cell in b.Refilled)
            a.Refilled.Enqueue(cell);
        return a;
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
        var admitting = state.Afloat || IsBelow(grid.Owner);
        if (state.Reindex || admitting != state.Admitting)
        {
            state.Admitting = admitting;
            state.Frontier.Clear();
            state.Queued.Clear();
            state.Supply.Clear();
            state.Reroute.Clear();
            state.Invalidated = 0;
            if (admitting && !state.Reindex)
            {
                foreach (var edge in state.Edges)
                    Expose(state, edge, edge);
            }
        }
        if (state.Reindex)
        {
            state.InitialIndex = true;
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
            state.InitialIndex = false;
            foreach (var at in state.Changes)
                state.Pending.Enqueue(at);
        }
        state.Changes.Clear();
    }

    private static void Expose(WGFloodComponent state, Vector2i at, Vector2i source)
    {
        if (state.Supply.TryAdd(at, source) && state.Queued.Add(at))
            state.Frontier.Enqueue(at);
    }

    /// <summary>Only revoke paths that depended on a blocked cell. Find alternate routes from their borders.</summary>
    private static int Reroute(WGFloodComponent state, int budget)
    {
        var used = 0;
        while (state.Invalidated < state.Reroute.Count && used < budget)
        {
            var at = state.Reroute[state.Invalidated++];
            used++;
            foreach (var dir in Sides)
            {
                var next = at + dir;
                if (state.Supply.TryGetValue(next, out var source) && source == at)
                {
                    state.Supply.Remove(next);
                    state.Reroute.Add(next);
                }
            }
        }

        while (state.Invalidated == state.Reroute.Count && state.Invalidated > 0 && used < budget)
        {
            var at = state.Reroute[--state.Invalidated];
            state.Reroute.RemoveAt(state.Invalidated);
            used++;
            if (!state.Deck.Contains(at) && !state.Passages.Contains(at))
                continue;
            if (state.Edges.Contains(at))
                Expose(state, at, at);
            else
            {
                foreach (var dir in Sides)
                {
                    if (!state.Supply.ContainsKey(at + dir))
                        continue;
                    Expose(state, at, at + dir);
                    break;
                }
            }
        }
        return used;
    }

    private void IndexCell(Entity<MapGridComponent> grid, WGFloodComponent state, Vector2i at)
    {
        var filled = state.Water.GetValueOrDefault(at).Float() / 1000f;
        var exists = _map.TryGetTile(grid.Comp, at, out var tile) && !tile.IsEmpty;
        var basin = exists && _turf.GetContentTileDefinition(tile).WGBasinDepth > 0;
        var open = exists && !_air.IsTileAirBlocked(grid, at, mapGridComp: grid.Comp);
        var wasEdge = state.Edges.Remove(at);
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
        if (open)
        {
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

        if (!state.Admitting)
            return;
        if (state.Edges.Contains(at))
        {
            Expose(state, at, at);
            state.Supply[at] = at;
        }
        else if ((!open || wasEdge) && state.Supply.Remove(at))
            state.Reroute.Add(at);
        else if (open && !state.Supply.ContainsKey(at) && !state.InitialIndex)
            state.Reroute.Add(at);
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
            var allowance = (indexing + remaining - 1) / remaining;
            var indexCells = Math.Min(state.Pending.Count, allowance);
            indexing -= indexCells;
            for (var j = 0; j < indexCells; j++)
                IndexCell((uid, grid), state, state.Pending.Dequeue());
            if (state.Pending.Count != 0)
                continue;
            indexing -= Reroute(state, allowance - indexCells);
            if (state.Reroute.Count != 0)
                continue;

            var cells = Math.Min(state.Frontier.Count, (budget + remaining - 1) / remaining);
            budget -= cells;
            for (var j = 0; j < cells; j++)
            {
                var at = state.Frontier.Dequeue();
                if (!state.Supply.ContainsKey(at))
                {
                    state.Queued.Remove(at);
                    continue;
                }
                if (state.Deck.Contains(at))
                {
                    var current = state.Water.GetValueOrDefault(at);
                    var volume = FixedPoint2.Min(1000, current + 250);
                    if (state.Water.Count == 0)
                        SampleSource((uid, grid), state, at);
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
                        Expose(state, next, at);
                }
            }
            if (!CheckBuoyancy((uid, grid), state) && state.Frontier.Count == 0)
                _active.Remove(uid);
        }
        if (_work.Count > 0)
            _first = (_first + 1) % _work.Count;
    }
}

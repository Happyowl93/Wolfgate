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
    internal readonly HashSet<Vector2i> Seals = new();
    internal bool Reindex = true;
    internal bool Rebuild;
    internal bool Afloat;
    internal float Flooded;
    internal int OverloadedSteps;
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

    private static readonly Vector2i[] Sides = { Vector2i.Up, Vector2i.Right, Vector2i.Down, Vector2i.Left };
    private readonly HashSet<EntityUid> _active = new();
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

        state.Seals.Add(ev.Position.Tile);
        Wake(ev.Position.Grid);
    }

    private void OnFloor(Entity<WGFloodComponent> ent, ref TileChangedEvent ev)
    {
        ent.Comp.Reindex = true;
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
        EnsureComp<WGFloodComponent>(grid).Rebuild = true;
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
        _liquids.SetColumn(grid, at, volume <= 0 ? default : new WGLiquidColumn(depth, depth, Color.FromHex("#337790"), false));
    }

    private bool Open(Entity<MapGridComponent> grid, Vector2i at)
    {
        return _map.TryGetTile(grid.Comp, at, out var tile) && !tile.IsEmpty &&
               _turf.GetContentTileDefinition(tile).WGBasinDepth == 0 &&
               !_air.IsTileAirBlocked(grid, at, mapGridComp: grid.Comp);
    }

    /// <summary>Drain only the connected compartment. An unsealed hull takes water back in.</summary>
    public Solution? Pump(EntityUid uid, Vector2i start, FixedPoint2 amount)
    {
        if (amount <= 0 || !TryComp<WGFloodComponent>(uid, out var state) || state.Water.Count == 0 ||
            !TryComp<MapGridComponent>(uid, out var grid))
            return null;
        var pending = new Queue<Vector2i>();
        var seen = new HashSet<Vector2i>();
        var taken = FixedPoint2.Zero;
        pending.Enqueue(start);
        while (pending.TryDequeue(out var at) && taken < amount && seen.Count < 256)
        {
            if (!seen.Add(at) || !Open((uid, grid), at))
                continue;
            if (state.Water.TryGetValue(at, out var water))
            {
                var portion = FixedPoint2.Min(water, amount - taken);
                Set((uid, grid), state, at, water - portion);
                taken += portion;
                if (state.Exposed.Contains(at))
                    Wake(uid);
            }
            foreach (var dir in Sides)
                pending.Enqueue(at + dir);
        }
        return taken > 0 ? new Solution("Water", taken) { Temperature = 285.15f } : null;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if ((_active.Count == 0 && _contacts.Count == 0) || _time.CurTime < _next)
            return;
        _next = _time.CurTime + TimeSpan.FromSeconds(0.5);
        Step();
    }

    /// <summary>Only structural changes require a full scan. Doors update just their own cell.</summary>
    private void Rebuild(Entity<MapGridComponent> grid, WGFloodComponent state)
    {
        state.Rebuild = false;
        state.Frontier.Clear();
        state.Exposed.Clear();
        if (state.Reindex)
        {
            state.Deck.Clear();
            state.Edges.Clear();
            state.Flooded = 0f;
            foreach (var at in state.Water.Keys.ToArray())
            {
                if (!_map.TryGetTile(grid.Comp, at, out var tile) || tile.IsEmpty)
                    Set(grid, state, at, 0);
            }
            foreach (var floor in _map.GetAllTiles(grid, grid.Comp))
            {
                if (!floor.Tile.IsEmpty)
                    IndexCell(grid, state, floor.GridIndices);
            }
            state.Reindex = false;
        }
        else
        {
            foreach (var at in state.Seals)
                IndexCell(grid, state, at);
        }
        state.Seals.Clear();

        if (!state.Afloat && !IsBelow(grid.Owner))
            return;
        foreach (var edge in state.Edges)
        {
            state.Exposed.Add(edge);
            state.Frontier.Enqueue(edge);
        }
    }

    private void IndexCell(Entity<MapGridComponent> grid, WGFloodComponent state, Vector2i at)
    {
        var filled = state.Water.GetValueOrDefault(at).Float() / 1000f;
        if (!Open(grid, at))
        {
            if (state.Deck.Remove(at))
                state.Flooded -= filled;
            state.Edges.Remove(at);
            return;
        }

        if (state.Deck.Add(at))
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
        var budget = 64;
        foreach (var uid in _active.ToArray())
        {
            if (!TryComp<WGFloodComponent>(uid, out var state) || !TryComp<MapGridComponent>(uid, out var grid) ||
                TerminatingOrDeleted(uid))
            {
                _active.Remove(uid);
                continue;
            }
            if (state.Rebuild)
                Rebuild((uid, grid), state);

            var cells = Math.Min(budget, state.Frontier.Count);
            budget -= cells;
            for (var i = 0; i < cells; i++)
            {
                var at = state.Frontier.Dequeue();
                var volume = FixedPoint2.Min(1000, state.Water.GetValueOrDefault(at) + 250);
                Set((uid, grid), state, at, volume);
                if (volume < 1000)
                    state.Frontier.Enqueue(at);
                foreach (var dir in Sides)
                {
                    var next = at + dir;
                    if (!state.Exposed.Contains(next) && state.Deck.Contains(next))
                    {
                        state.Exposed.Add(next);
                        state.Frontier.Enqueue(next);
                    }
                }
            }
            if (!CheckBuoyancy((uid, grid), state) && state.Frontier.Count == 0)
                _active.Remove(uid);
        }
    }
}

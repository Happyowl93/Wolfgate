using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._WG.Liquids;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Damage.Components;
using Content.Shared.Maps;
using Content.Shared.Movement.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.Liquids;

/// <summary>Short-lived contamination on infinite sources. No puddle or solution entity is required.</summary>
public sealed partial class WGSeaSpillSystem : EntitySystem
{
    [Dependency] private WGLiquidSystem _water = default!;
    [Dependency] private WGBasinSystem _pools = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private AtmosphereSystem _air = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private ReactiveSystem _reactive = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private Content.Shared.Damage.Systems.StaminaSystem _stamina = default!;
    [Dependency] private Content.Shared.Mobs.Systems.MobStateSystem _mobs = default!;

    private readonly record struct Cell(EntityUid Grid, Vector2i At);
    private readonly Dictionary<Cell, Solution> _patches = new();
    private readonly Queue<(Cell Key, Solution Patch)> _pending = new();
    private readonly List<(Cell Key, Solution Patch)> _moving = new(64);
    private readonly HashSet<EntityUid> _swimmers = new();
    private readonly List<EntityUid> _left = new();
    private TimeSpan _next;

    /// <summary>Active contaminated cells.</summary>
    public int Active => _patches.Count;

    /// <summary>Total volume absorbed into the surrounding sea, including dilution on unloading.</summary>
    public double Diluted { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InputMoverComponent, WGLiquidContactEvent>(OnWet);
        SubscribeLocalEvent<StaminaComponent, MoveEvent>(OnLayerChange);
        SubscribeLocalEvent<StaminaComponent, MapInitEvent>(OnSwimmerInit);
        SubscribeLocalEvent<WGLiquidSurfaceComponent, TileChangedEvent>(OnTerrainChanged);
        SubscribeLocalEvent<WGLiquidSurfaceComponent, EntityTerminatingEvent>(OnShutdown);
    }

    /// <summary>Flow alternates between neighbouring channels. Shallow shores and lakes are still.</summary>
    public static Vector2i Current(Vector2i at, float depth)
    {
        if (depth < 1f)
            return Vector2i.Zero;
        return ((at.Y >> 5) & 1) == 0 ? Vector2i.Right : Vector2i.Left;
    }

    /// <summary>Retire contamination before a new floor can reuse its column.</summary>
    private void OnTerrainChanged(Entity<WGLiquidSurfaceComponent> ent, ref TileChangedEvent ev)
    {
        if (_patches.Count == 0)
            return;
        foreach (var change in ev.Changes)
        {
            var key = new Cell(ent.Owner, change.GridIndices);
            if (change.OldTile.TypeId == change.NewTile.TypeId || !_patches.Remove(key, out var patch))
                continue;
            Diluted += patch.Volume.Float();
            if (ent.Comp.Columns.TryGetValue(key.At, out var column) && column.Infinite)
                _water.SetColumn(ev.Entity, key.At, default);
        }
    }

    private void OnShutdown(Entity<WGLiquidSurfaceComponent> ent, ref EntityTerminatingEvent args)
    {
        foreach (var (key, patch) in _patches)
        {
            if (key.Grid != ent.Owner)
                continue;
            Diluted += patch.Volume.Float();
            _patches.Remove(key);
        }
    }

    /// <summary>Return the remaining undiluted fraction of a spill for inspection.</summary>
    public Solution? At(EntityUid uid, Vector2i at) => _patches.GetValueOrDefault(new Cell(uid, at));

    /// <summary>Absorb spills into open water after ordinary tile reactions.</summary>
    public bool Absorb(TileRef tile, Solution input)
    {
        var def = _turf.GetContentTileDefinition(tile);
        if (def.WGLiquidDepth <= 0 || !TryComp<MapGridComponent>(tile.GridUid, out var grid))
            return false;
        if (input.Contents.Count == 1 && input.Contents[0].Reagent.Prototype == def.Reagent)
        {
            Diluted += input.Volume.Float();
            return true;
        }

        Deposit(new Cell(tile.GridUid, tile.GridIndices), grid, def, input);
        return true;
    }

    private void Deposit(Cell key, MapGridComponent grid, ContentTileDefinition def, Solution input)
    {
        if (!_patches.TryGetValue(key, out var patch))
        {
            if (_patches.Count >= 512)
            {
                Diluted += input.Volume.Float();
                return;
            }
            _patches[key] = patch = new Solution();
            _pending.Enqueue((key, patch));
        }

        patch.AddSolution(input, _proto);
        if (patch.Volume > 200)
        {
            Diluted += (patch.Volume - 200).Float();
            patch.RemoveSolution(patch.Volume - 200);
        }
        var tint = Color.InterpolateBetween(def.WGWaterColor, patch.GetColor(_proto).WithAlpha(1f), Math.Min(0.9f, patch.Volume.Float() / 50f));
        _water.SetColumn((key.Grid, grid), key.At, new WGLiquidColumn(def.WGLiquidDepth, 0, tint, true));
    }

    private void OnSwimmerInit(Entity<StaminaComponent> ent, ref MapInitEvent args)
    {
        if (HasComp<WGSwimBelowComponent>(Transform(ent).ParentUid))
            TrackDiver(ent);
    }

    private void OnLayerChange(Entity<StaminaComponent> ent, ref MoveEvent args)
    {
        if (args.OldPosition.EntityId != args.NewPosition.EntityId &&
            HasComp<WGSwimBelowComponent>(args.NewPosition.EntityId))
            TrackDiver(ent);
    }

    /// <summary>Divers can stop treading but must reach a dry deck or shallow water to rest.</summary>
    private void TrackDiver(Entity<StaminaComponent> ent)
    {
        _swimmers.Add(ent.Owner);
        HoldRecovery(ent.Owner, ent.Comp);
    }

    private void HoldRecovery(EntityUid uid, StaminaComponent stamina)
    {
        if (stamina.Critical || stamina.StaminaDamage <= 0f || stamina.NextUpdate >= _time.CurTime + TimeSpan.FromSeconds(1.5))
            return;
        stamina.NextUpdate = _time.CurTime + TimeSpan.FromSeconds(3);
        Dirty(uid, stamina);
    }

    private void OnWet(Entity<InputMoverComponent> ent, ref WGLiquidContactEvent args)
    {
        if (!args.Column.Flood && args.Column.Depth >= WGSwimming.MinimumDepth ||
            HasComp<WGSwimBelowComponent>(Transform(ent).ParentUid))
            _swimmers.Add(ent);
        else
            _swimmers.Remove(ent);

        var xform = Transform(ent);
        if (args.Column.Depth <= 0 || xform.GridUid is not { } uid || !TryComp<MapGridComponent>(uid, out var grid))
            return;

        if (args.Column.Flood)
        {
            if (TryComp<WGFloodComponent>(uid, out var hull) && hull.Reagent != "Water")
                _reactive.DoEntityReaction(ent, new Solution(hull.Reagent, 1), ReactionMethod.Touch);
            return;
        }

        var at = _map.TileIndicesFor(uid, grid, xform.Coordinates);
        var mix = At(uid, at) ?? _pools.Contents(uid, at);
        if (mix == null || mix.Volume <= 0 || mix.GetTotalPrototypeQuantity("Water") == mix.Volume)
            return;

        // A contact sample applies surface effects without draining a pool for each step.
        _reactive.DoEntityReaction(ent, mix.Clone().SplitSolution(FixedPoint2.Min(1, mix.Volume)), ReactionMethod.Touch);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_time.CurTime < _next || _pending.Count == 0 && _swimmers.Count == 0)
            return;
        _next = _time.CurTime + TimeSpan.FromSeconds(1);
        Step();
        foreach (var uid in _swimmers)
        {
            if (TryComp<StaminaComponent>(uid, out var diver) && !TerminatingOrDeleted(uid) &&
                HasComp<WGSwimBelowComponent>(Transform(uid).ParentUid))
            {
                HoldRecovery(uid, diver);
                continue;
            }
            if (TerminatingOrDeleted(uid) || !TryComp<PhysicsComponent>(uid, out var body) ||
                _water.Contact(uid) is not { Flood: false, Depth: >= WGSwimming.MinimumDepth } column)
            {
                _left.Add(uid);
                continue;
            }
            TreadWater(uid);
            if (!column.Infinite)
                continue;
            var flow = Current(Transform(uid).LocalPosition.Floored(), column.Depth);
            _physics.ApplyLinearImpulse(uid, (Vector2) flow * (0.45f * body.Mass), body: body);
        }
        foreach (var uid in _left)
            _swimmers.Remove(uid);
        _left.Clear();
    }

    /// <summary>Charge for keeping the head up even at rest. The shore restores ordinary recovery.</summary>
    private void TreadWater(EntityUid uid)
    {
        if (!TryComp<Content.Shared.Damage.Components.StaminaComponent>(uid, out var stamina) ||
            stamina.Critical || _mobs.IsIncapacitated(uid))
            return;

        var reserve = WGSwimming.Reserve(stamina);
        if (reserve > 0f)
            _stamina.TakeStaminaDamage(uid, Math.Min(reserve, WGSwimming.EffortPerSecond), stamina,
                visual: false, immediate: false);
        else
            HoldRecovery(uid, stamina);
    }

    /// <summary>Advance at most 64 patches. At most 20 steps survive the local dilution rate.</summary>
    public void Step()
    {
        // Detach the entire batch so a downstream neighbour cannot carry the same sample twice.
        _moving.Clear();
        var count = Math.Min(64, _pending.Count);
        for (var i = 0; i < count; i++)
        {
            var (key, patch) = _pending.Dequeue();
            if (_patches.GetValueOrDefault(key) != patch)
                continue;
            _patches.Remove(key);
            _moving.Add((key, patch));
            if (TryComp<WGLiquidSurfaceComponent>(key.Grid, out var surface) &&
                surface.Columns.TryGetValue(key.At, out var column) && column.Infinite &&
                TryComp<MapGridComponent>(key.Grid, out var grid))
                _water.SetColumn((key.Grid, grid), key.At, default);
        }

        foreach (var (key, patch) in _moving)
        {
            var uid = key.Grid;
            if (!TryComp<MapGridComponent>(uid, out var grid))
                continue;
            if (!_map.TryGetTile(grid, key.At, out var tile) || _turf.GetContentTileDefinition(tile).WGLiquidDepth <= 0)
            {
                Diluted += patch.Volume.Float();
                continue;
            }

            var loss = FixedPoint2.Min(10, patch.Volume);
            patch.RemoveSolution(loss);
            Diluted += loss.Float();
            if (patch.Volume <= 0)
                continue;
            var def = _turf.GetContentTileDefinition(tile);
            var to = key.At + Current(key.At, def.WGLiquidDepth);
            if (to != key.At && _map.TryGetTile(grid, to, out var next) &&
                _turf.GetContentTileDefinition(next).WGLiquidDepth >= 1 &&
                !_air.IsTileAirBlocked(uid, key.At, mapGridComp: grid) && !_air.IsTileAirBlocked(uid, to, mapGridComp: grid))
                Deposit(new Cell(uid, to), grid, _turf.GetContentTileDefinition(next), patch);
            else
                Deposit(key, grid, def, patch);
        }
        _moving.Clear();
    }
}

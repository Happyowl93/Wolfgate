using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._WG.Liquids;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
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
    private readonly Queue<Cell> _pending = new();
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
        SubscribeLocalEvent<WGLiquidSurfaceComponent, EntityTerminatingEvent>(OnShutdown);
    }

    /// <summary>Flow alternates between neighbouring channels. Shallow shores and lakes are still.</summary>
    public static Vector2i Current(Vector2i at, float depth)
    {
        if (depth < 1f)
            return Vector2i.Zero;
        return ((at.Y >> 5) & 1) == 0 ? Vector2i.Right : Vector2i.Left;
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
            _pending.Enqueue(key);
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

    private void OnWet(Entity<InputMoverComponent> ent, ref WGLiquidContactEvent args)
    {
        if (!args.Column.Flood && args.Column.Depth >= WGSwimming.MinimumDepth)
            _swimmers.Add(ent);
        else
            _swimmers.Remove(ent);

        var xform = Transform(ent);
        if (args.Column.Depth <= 0 || xform.GridUid is not { } uid || !TryComp<MapGridComponent>(uid, out var grid))
            return;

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
        else if (stamina.NextUpdate < _time.CurTime + TimeSpan.FromSeconds(1.5))
        {
            stamina.NextUpdate = _time.CurTime + TimeSpan.FromSeconds(3);
            Dirty(uid, stamina);
        }
    }

    /// <summary>Advance at most 64 patches. At most 20 steps survive the local dilution rate.</summary>
    public void Step()
    {
        var count = Math.Min(64, _pending.Count);
        for (var i = 0; i < count; i++)
        {
            var key = _pending.Dequeue();
            var uid = key.Grid;
            if (!_patches.Remove(key, out var patch) || !TryComp<MapGridComponent>(uid, out var grid))
                continue;
            _water.SetColumn((uid, grid), key.At, default);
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
    }
}

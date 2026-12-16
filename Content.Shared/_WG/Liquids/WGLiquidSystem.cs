using Content.Shared._WG.GroundCover;
using Content.Shared.Gravity;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Physics.Events;
using Content.Shared.Maps;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Tag;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared._WG.Liquids;

/// <summary>Visible water column above a tile, in metres relative to the rim.</summary>
[Serializable, Robust.Shared.Serialization.NetSerializable]
public readonly record struct WGLiquidColumn(float Depth, float Surface, Color Tint, bool Infinite)
{
    /// <summary>Fraction of a sprite under the surface.</summary>
    public float Submersion => Math.Clamp(Depth * 0.56f, 0f, 0.48f);

    /// <summary>Movement through an unbridged water column.</summary>
    public float Speed => Depth switch
    {
        <= 0f => 1f,
        < 0.35f => 0.8f,
        < 1f => 0.5f,
        _ => 0.38f,
    };
}

/// <summary>Enables boat wakes on the client without replicating particles.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WGMarineWakeComponent : Component;

/// <summary>Only finite or disturbed columns are stored on a grid.</summary>
[RegisterComponent]
public sealed partial class WGLiquidSurfaceComponent : Component
{
    /// <summary>Columns that differ from their terrain.</summary>
    public readonly Dictionary<Vector2i, WGLiquidColumn> Columns = new();
}

/// <summary>One local liquid column changed or was cleared.</summary>
[ByRefEvent]
public readonly record struct WGColumnChangedEvent(Vector2i Cell, WGLiquidColumn Column);

/// <summary>Raised on a mover when its immersion changes.</summary>
[ByRefEvent]
public readonly record struct WGLiquidContactEvent(WGLiquidColumn Column);

/// <summary>Reads actual terrain and local changes on the grid the traveller stands on.</summary>
public sealed partial class WGLiquidSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    private readonly HashSet<Entity<InputMoverComponent>> _occupants = new();
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedGravitySystem _gravity = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private TagSystem _tags = default!;

    private static readonly ProtoId<TagPrototype> Catwalk = "Catwalk";
    private readonly Dictionary<EntityUid, WGLiquidColumn> _wet = new();
    private static readonly SoundSpecifier Splash = new SoundCollectionSpecifier("FootstepWater");
    private HashSet<EntityUid> _changed = new();
    private HashSet<EntityUid> _processing = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TileChangedEvent>(OnTiles);
        SubscribeLocalEvent<WGSnowFootstepEvent>(OnFootstep);
        SubscribeLocalEvent<InputMoverComponent, PhysicsBodyStatusChangedEvent>(OnAir);
        SubscribeLocalEvent<InputMoverComponent, WeightlessnessChangedEvent>(OnGravity);
        SubscribeLocalEvent<InputMoverComponent, MoveEvent>(OnMove);
        SubscribeLocalEvent<InputMoverComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<InputMoverComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<InputMoverComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
    }

    /// <summary>Keep only changed columns and wake occupants of the changed cell.</summary>
    public void SetColumn(Entity<MapGridComponent> grid, Vector2i cell, WGLiquidColumn column)
    {
        var surface = EnsureComp<WGLiquidSurfaceComponent>(grid);
        if (surface.Columns.GetValueOrDefault(cell) == column)
            return;
        if (column.Depth <= 0)
            surface.Columns.Remove(cell);
        else
            surface.Columns[cell] = column;
        RefreshTile(grid, cell);
        var ev = new WGColumnChangedEvent(cell, column);
        RaiseLocalEvent(grid.Owner, ref ev);
    }

    /// <summary>Returns the current surface without allocating state for ordinary terrain.</summary>
    public WGLiquidColumn At(EntityUid grid, Vector2i index, Tile tile)
    {
        if (TryComp<WGLiquidSurfaceComponent>(grid, out var surface) &&
            surface.Columns.TryGetValue(index, out var changed))
            return changed;

        var def = _turf.GetContentTileDefinition(tile);
        return def.WGLiquidDepth > 0
            ? new WGLiquidColumn(def.WGLiquidDepth, 0, def.WGWaterColor, true)
            : default;
    }

    /// <summary>Accounts for bridges and airborne travellers before applying contact effects.</summary>
    public WGLiquidColumn Contact(EntityUid uid)
    {
        var xform = Transform(uid);
        if (xform.GridUid is not { } grid || xform.ParentUid != grid ||
            !TryComp<MapGridComponent>(grid, out var mapGrid) ||
            !_map.TryGetTileRef(grid, mapGrid, xform.Coordinates, out var tile))
            return default;

        var column = At(grid, tile.GridIndices, tile.Tile);
        if (column.Depth <= 0 || TryComp<PhysicsComponent>(uid, out var body) && body.BodyStatus == BodyStatus.InAir ||
            _gravity.IsWeightless(uid))
            return default;

        var anchored = _map.GetAnchoredEntities(grid, mapGrid, tile.GridIndices);
        while (anchored.MoveNext(out var other))
        {
            if (_tags.HasTag(other.Value, Catwalk))
                return default;
        }

        return column;
    }

    private void OnTiles(ref TileChangedEvent args)
    {
        foreach (var cell in args.Changes)
        {
            if (cell.OldTile.IsEmpty || cell.NewTile.IsEmpty ||
                _turf.GetContentTileDefinition(cell.OldTile).WGLiquidDepth ==
                _turf.GetContentTileDefinition(cell.NewTile).WGLiquidDepth)
                continue;
            RefreshTile(args.Entity, cell.GridIndices);
        }
    }

    /// <summary>Queue movers standing where a basin, flood or ice sheet changed.</summary>
    public void RefreshTile(Entity<MapGridComponent> grid, Vector2i cell)
    {
        _occupants.Clear();
        _lookup.GetEntitiesInRange(_map.GridTileToLocal(grid, grid.Comp, cell), 0.8f, _occupants, LookupFlags.Dynamic);
        foreach (var ent in _occupants)
            _changed.Add(ent.Owner);
    }

    private void OnAir(Entity<InputMoverComponent> ent, ref PhysicsBodyStatusChangedEvent args)
    {
        _changed.Add(ent);
    }

    private void OnGravity(Entity<InputMoverComponent> ent, ref WeightlessnessChangedEvent args)
    {
        _changed.Add(ent);
    }

    private void OnFootstep(ref WGSnowFootstepEvent args)
    {
        if (args.Sound == null && _wet.ContainsKey(args.User))
            args.Sound = Splash;
    }

    private void OnMove(Entity<InputMoverComponent> ent, ref MoveEvent args)
    {
        if (args.OldPosition.EntityId != args.NewPosition.EntityId ||
            args.OldPosition.Position.Floored() != args.NewPosition.Position.Floored())
            _changed.Add(ent);
    }

    private void OnMapInit(Entity<InputMoverComponent> ent, ref MapInitEvent args)
    {
        _changed.Add(ent);
    }

    private void OnShutdown(Entity<InputMoverComponent> ent, ref ComponentShutdown args)
    {
        _changed.Remove(ent);
        _wet.Remove(ent);
    }

    /// <summary>Refresh stationary occupants when the surface under them changes.</summary>
    public void Refresh(EntityUid uid)
    {
        if (HasComp<InputMoverComponent>(uid))
            _changed.Add(uid);
    }

    private void OnSpeed(Entity<InputMoverComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (!_wet.TryGetValue(ent, out var column))
            return;

        var cap = new GetSpeedModifierContactCapEvent();
        RaiseLocalEvent(ent, ref cap);
        args.ModifySpeed(MathF.Max(column.Speed, cap.MaxWalkSlowdown), MathF.Max(column.Speed, cap.MaxSprintSlowdown));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_changed.Count == 0)
            return;

        (_processing, _changed) = (_changed, _processing);
        foreach (var uid in _processing)
        {
            if (TerminatingOrDeleted(uid) || !HasComp<InputMoverComponent>(uid))
                continue;

            var column = Contact(uid);
            if (_wet.GetValueOrDefault(uid) == column)
                continue;
            if (column.Depth > 0)
                _wet[uid] = column;
            else
                _wet.Remove(uid);

            if (HasComp<MovementSpeedModifierComponent>(uid))
                _movement.RefreshMovementSpeedModifiers(uid);
            var ev = new WGLiquidContactEvent(column);
            RaiseLocalEvent(uid, ref ev);
        }
        _processing.Clear();
    }
}

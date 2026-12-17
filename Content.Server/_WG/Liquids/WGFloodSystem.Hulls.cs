using System.Linq;
using System.Numerics;
using Content.Server._CE.ZLevels.Core;
using Content.Server._NF.Shuttles.Components;
using Content.Server.Parallax;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._WG.Liquids;
using Content.Shared.Mobs.Components;
using Content.Shared.Parallax.Biomes;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Server._WG.Liquids;

public sealed partial class WGFloodSystem
{
    [Dependency] private ShuttleSystem _shuttle = default!;
    [Dependency] private CEZLevelsSystem _levels = default!;
    [Dependency] private BiomeSystem _biome = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;

    private readonly HashSet<EntityUid> _contacts = new();
    private readonly HashSet<EntityUid> _occupants = new();
    private List<Entity<MapGridComponent>> _nearby = new();

    private void InitializeHullContact()
    {
        SubscribeLocalEvent<MapGridComponent, MapInitEvent>(OnHullInit);
        SubscribeLocalEvent<ShuttleComponent, MoveEvent>(OnHullMoved);
    }

    private bool IsBelow(EntityUid uid) =>
        TryComp<WGOceanLayerComponent>(Transform(uid).MapUid, out var sea) && sea.Submerged;

    private void OnHullInit(Entity<MapGridComponent> ent, ref MapInitEvent args)
    {
        if (!HasComp<MapComponent>(ent) && HasComp<WGOceanLayerComponent>(Transform(ent).MapUid))
            _contacts.Add(ent.Owner);
    }

    private void OnHullMoved(Entity<ShuttleComponent> ent, ref MoveEvent args)
    {
        if (HasComp<WGOceanLayerComponent>(args.NewPosition.EntityId) ||
            HasComp<WGOceanLayerComponent>(args.OldPosition.EntityId))
            _contacts.Add(ent.Owner);
    }

    /// <summary>Coalesce movement until the next water step. Settled ships cost no polling.</summary>
    private void CheckContacts()
    {
        if (_contacts.Count == 0)
            return;

        foreach (var uid in _contacts.ToArray())
        {
            _contacts.Remove(uid);
            if (TerminatingOrDeleted(uid) || !TryComp<MapGridComponent>(uid, out var grid) || HasComp<MapComponent>(uid))
                continue;

            var below = IsBelow(uid);
            if (below && HasComp<ForceAnchorComponent>(uid))
                Anchor(uid);
            var afloat = !below && CanFloat(uid) && DepthUnder((uid, grid)) >= WGSwimming.MinimumDepth;
            if (!TryComp<WGFloodComponent>(uid, out var state))
            {
                if (!afloat && !below)
                    continue;
                state = EnsureComp<WGFloodComponent>(uid);
            }
            else if (state.Afloat == afloat && !below)
                continue;

            state.Afloat = afloat;
            state.OverloadedSteps = 0;
            Wake(uid);
            if (afloat)
                Splash((uid, grid));
        }
    }

    /// <summary>A ship that sinks after map initialization also needs its body locked immediately.</summary>
    private void Anchor(EntityUid uid)
    {
        EnsureComp<ForceAnchorComponent>(uid);
        EnsureComp<PreventGridAnchorChangesComponent>(uid);
        _shuttle.Disable(uid, force: true);
    }

    private bool CanFloat(EntityUid uid) =>
        TryComp<PhysicsComponent>(uid, out var body) && body.BodyType == BodyType.Dynamic &&
        !HasComp<ForceAnchorComponent>(uid) && !HasComp<CEZMappingAnchorGridComponent>(uid) &&
        !HasComp<WGBuoyantComponent>(uid);

    private Vector2i TileBelow(Entity<MapGridComponent> layer, Matrix3x2 matrix, float tileSize, Vector2i cell)
    {
        var centre = ((Vector2) cell + new Vector2(0.5f)) * tileSize;
        return _map.WorldToTile(layer, layer.Comp, Vector2.Transform(centre, matrix));
    }

    /// <summary>The shallowest real hull tile sets the draft. Unknown terrain and dry land give support.</summary>
    public float DepthUnder(Entity<MapGridComponent> hull)
    {
        if (Transform(hull).MapUid is not { } map || !TryComp<WGOceanLayerComponent>(map, out var layer) ||
            layer.Submerged || !TryComp<MapGridComponent>(map, out var surface))
            return 0f;

        var matrix = _transform.GetWorldMatrix(hull);
        var depth = float.MaxValue;
        foreach (var tile in _map.GetAllTiles(hull, hull.Comp))
        {
            if (tile.Tile.IsEmpty)
                continue;
            var at = TileBelow((map, surface), matrix, hull.Comp.TileSize, tile.GridIndices);
            if (!_map.TryGetTile(surface, at, out var water) || water.IsEmpty)
                return 0f;
            var def = _turf.GetContentTileDefinition(water);
            if (def.WGSeabedTile == null)
                return 0f;
            depth = Math.Min(depth, def.WGLiquidDepth);
        }
        return depth == float.MaxValue ? 0f : depth;
    }

    /// <summary>Reduce vertical impact by up to 30% in a trench. A grounded bow still takes the full hit.</summary>
    public float WaterImpact(Entity<MapGridComponent> hull, float impact) =>
        impact * (1f - 0.30f * Math.Clamp(DepthUnder(hull) / 8f, 0f, 1f));

    private void Splash(Entity<MapGridComponent> hull)
    {
        if (Transform(hull).MapUid is not { } map)
            return;
        var box = _transform.GetWorldMatrix(hull).TransformBox(hull.Comp.LocalAABB);
        RaiseNetworkEvent(new WGSplashdownEvent
        {
            Map = GetNetEntity(map),
            Centre = box.Center,
            Radius = Math.Clamp(Math.Max(box.Width, box.Height) * 0.5f, 1f, 12f),
        }, Filter.Pvs(hull.Owner));
    }

    /// <summary>Try to sink every six consecutive half-second steps at or above half capacity.</summary>
    private bool CheckBuoyancy(Entity<MapGridComponent> hull, WGFloodComponent state)
    {
        if (!state.Afloat || state.Deck.Count == 0 || state.Flooded * 2f < state.Deck.Count)
        {
            state.OverloadedSteps = 0;
            return false;
        }
        if (++state.OverloadedSteps < 6)
            return true;

        if (!CanFloat(hull) || DepthUnder(hull) < WGSwimming.MinimumDepth ||
            !TryComp<WGOceanLayerComponent>(Transform(hull).MapUid, out var sea))
        {
            _contacts.Add(hull.Owner);
            return false;
        }

        if (!ClearBelow(hull, sea.Other) || !_levels.WgSinkHull(hull.Owner, sea.Other))
        {
            state.OverloadedSteps = 0;
            return true;
        }

        state.Afloat = false;
        Anchor(hull.Owner);
        Wake(hull.Owner);
        return true;
    }

    /// <summary>Keep occupied grids, divers and solid terrain clear of the entire landing.</summary>
    private bool ClearBelow(Entity<MapGridComponent> hull, EntityUid target)
    {
        if (!TryComp<MapGridComponent>(target, out var bed) || !TryComp<BiomeComponent>(target, out var biome))
            return false;

        var matrix = _transform.GetWorldMatrix(hull);
        var box = matrix.TransformBox(hull.Comp.LocalAABB);
        var mapId = Transform(target).MapID;
        _nearby.Clear();
        _map.FindGridsIntersecting(mapId, box, ref _nearby, approx: false, includeMap: false);
        if (_nearby.Count != 0)
            return false;
        _occupants.Clear();
        _lookup.GetEntitiesIntersecting(mapId, box, _occupants, LookupFlags.Dynamic | LookupFlags.Uncontained);
        foreach (var uid in _occupants)
        {
            if (HasComp<MobStateComponent>(uid))
                return false;
        }

        foreach (var tile in _map.GetAllTiles(hull, hull.Comp))
        {
            if (tile.Tile.IsEmpty)
                continue;
            var at = TileBelow((target, bed), matrix, hull.Comp.TileSize, tile.GridIndices);
            if (!_map.TryGetTile(bed, at, out var floor) || floor.IsEmpty)
                _biome.WgLoadSeabedTile((target, biome, bed), at);
            if (!_map.TryGetTile(bed, at, out floor) || floor.IsEmpty ||
                _turf.GetContentTileDefinition(floor).WGBedDepth < WGSwimming.MinimumDepth)
                return false;
        }
        return !_levels.WgObstacleUnder(hull.Owner, target);
    }
}

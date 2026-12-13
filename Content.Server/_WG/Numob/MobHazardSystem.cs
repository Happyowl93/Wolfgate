using System.Collections.Concurrent;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NPC.Pathfinding;
using Content.Server.Temperature.Components;
using Content.Server.Tiles;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Damage;
using Content.Shared.GameTicking;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Tells a mob which tiles would hurt it, from hazard entities, bad air and recent hurt.</summary>
public sealed partial class MobHazardSystem : EntitySystem
{
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private BarotraumaSystem _barotrauma = default!;
    [Dependency] private FlammableSystem _flammable = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>The set the pathfinder routes round.</summary>
    public static readonly ProtoId<MobHazardSetPrototype> DefaultSet = "Default";

    private static readonly TimeSpan LearnedMemory = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SweepEvery = TimeSpan.FromSeconds(5);
    private const int LearnedCap = 64;
    private const float MinMoles = 1f;

    private readonly ConcurrentDictionary<ProtoId<MobHazardSetPrototype>, ComponentRegistration[]> _sets = new();
    private readonly ConcurrentDictionary<string, bool> _hazardPrototypes = new();
    private EntityQuery<MetaDataComponent> _metaQuery;
    private readonly Dictionary<EntityUid, Dictionary<Vector2i, TimeSpan>> _learned = new();
    private readonly List<EntityUid> _emptyGrids = new();
    private readonly List<Vector2i> _expired = new();
    private TimeSpan _nextSweep;

    public override void Initialize()
    {
        base.Initialize();

        _metaQuery = GetEntityQuery<MetaDataComponent>();
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        InitializeExplosives();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        UpdateExplosives(now);
        if (now < _nextSweep || _learned.Count == 0)
            return;

        _nextSweep = now + SweepEvery;
        _emptyGrids.Clear();
        foreach (var (grid, tiles) in _learned)
        {
            _expired.Clear();
            foreach (var (tile, until) in tiles)
            {
                if (now >= until)
                    _expired.Add(tile);
            }

            foreach (var tile in _expired)
            {
                tiles.Remove(tile);
            }

            if (tiles.Count == 0 || TerminatingOrDeleted(grid))
                _emptyGrids.Add(grid);
        }

        foreach (var grid in _emptyGrids)
        {
            _learned.Remove(grid);
        }
    }

    /// <summary>Whether the entity is a hazard in the default set, for the pathfinder.</summary>
    public bool IsHazardEntity(EntityUid uid)
    {
        // The navmesh build asks this for every entity in a chunk, from several threads, so it is kept per prototype.
        if (!_metaQuery.TryGetComponent(uid, out var meta) || meta.EntityPrototype is not { } prototype)
            return Matches(uid, DefaultSet);

        if (_hazardPrototypes.TryGetValue(prototype.ID, out var known))
            return known;

        known = Matches(uid, DefaultSet);
        _hazardPrototypes[prototype.ID] = known;
        return known;
    }

    /// <summary>Whether the tile would hurt the mob.</summary>
    public bool IsHazard(Entity<MobHazardComponent?> mob, EntityUid grid, Vector2i tile)
    {
        if (!Resolve(mob, ref mob.Comp, false) || !TryComp<MapGridComponent>(grid, out var gridComp))
            return false;

        if (_learned.TryGetValue(grid, out var tiles)
            && tiles.TryGetValue(tile, out var until)
            && _timing.CurTime < until)
            return true;

        if (InBlast(mob.Comp, grid, tile))
            return true;

        var anchored = _map.GetAnchoredEntitiesEnumerator(grid, gridComp, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (Matches(uid.Value, mob.Comp.Set))
                return true;
        }

        return HarmfulAir(mob, grid, tile);
    }

    /// <summary>Whether the point would hurt the mob. Points off any grid are never hazards.</summary>
    public bool IsHazard(Entity<MobHazardComponent?> mob, EntityCoordinates coordinates)
    {
        if (_transform.GetGrid(coordinates) is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return false;

        return IsHazard(mob, grid, _map.CoordinatesToTile(grid, gridComp, coordinates));
    }

    /// <summary>Whether any node of the path would hurt the mob.</summary>
    public bool PathCrossesHazard(Entity<MobHazardComponent?> mob, PathResultEvent path)
    {
        if (!Resolve(mob, ref mob.Comp, false))
            return false;

        foreach (var node in path.Path)
        {
            if (IsHazard(mob, node.Coordinates))
                return true;
        }

        return false;
    }

    /// <summary>Whether the mob stands on a hazard or was hurt by its surroundings a moment ago.</summary>
    public bool InHazard(Entity<MobHazardComponent?> mob)
    {
        if (!Resolve(mob, ref mob.Comp, false))
            return false;

        return _timing.CurTime < mob.Comp.HurtUntil || IsHazard(mob, Transform(mob).Coordinates);
    }

    /// <summary>Whether the mob burns on a tile that is otherwise safe, so rolling puts it out.</summary>
    public bool ShouldResistFire(Entity<MobHazardComponent?> mob)
    {
        return Resolve(mob, ref mob.Comp, false)
            && TryComp<FlammableComponent>(mob, out var flammable)
            && flammable is { OnFire: true, Resisting: false }
            && !IsHazard(mob, Transform(mob).Coordinates);
    }

    /// <summary>Stops, drops and rolls to put the mob out.</summary>
    public void ResistFire(EntityUid uid)
    {
        _flammable.Resist(uid);
    }

    /// <summary>The free tiles within the mob's escape range that would not hurt it, nearest first.</summary>
    public IEnumerable<EntityCoordinates> SafeTiles(Entity<MobHazardComponent> mob, PathfindingSystem pathfinding)
    {
        var xform = Transform(mob);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            yield break;

        var origin = _map.CoordinatesToTile(grid, gridComp, xform.Coordinates);
        for (var ring = 1; ring <= mob.Comp.EscapeRange; ring++)
        {
            for (var x = -ring; x <= ring; x++)
            {
                for (var y = -ring; y <= ring; y++)
                {
                    if (Math.Abs(x) != ring && Math.Abs(y) != ring)
                        continue;

                    var tile = origin + new Vector2i(x, y);
                    var coordinates = _map.GridTileToLocal(grid, gridComp, tile);
                    if (pathfinding.GetPoly(coordinates) is not { Data.IsFreeSpace: true }
                        || IsHazard((mob, mob.Comp), grid, tile))
                        continue;

                    yield return coordinates;
                }
            }
        }
    }

    /// <summary>Remembers the mob's tile as a hazard when damage with no attacker hurt it there.</summary>
    public void RecordHurt(Entity<MobHazardComponent?> mob, DamageSpecifier delta)
    {
        // A burning mob's fire moves with it, so it marks no tile.
        if (!Resolve(mob, ref mob.Comp, false)
            || !HurtBySurroundings(mob.Comp, delta)
            || TryComp<FlammableComponent>(mob, out var flammable) && flammable.OnFire)
            return;

        var now = _timing.CurTime;
        if (now < mob.Comp.AreaHurtUntil)
            return;

        var xform = Transform(mob);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return;

        var tile = _map.CoordinatesToTile(grid, gridComp, xform.Coordinates);
        // Hurt on tile after tile follows the mob, so it is ignored for a while and its tiles are forgotten.
        if (FollowsMob(mob.Comp, grid, tile, now))
        {
            mob.Comp.AreaHurtUntil = now + mob.Comp.AreaIgnore;
            mob.Comp.HurtUntil = TimeSpan.Zero;
            if (_learned.TryGetValue(grid, out var marked))
            {
                foreach (var (hurtGrid, hurtTile, _) in mob.Comp.RecentHurt)
                {
                    if (hurtGrid == grid)
                        marked.Remove(hurtTile);
                }
            }

            mob.Comp.RecentHurt.Clear();
            return;
        }

        mob.Comp.HurtUntil = now + mob.Comp.HurtMemory;
        if (!_learned.TryGetValue(grid, out var tiles))
            _learned[grid] = tiles = new Dictionary<Vector2i, TimeSpan>();

        if (!tiles.ContainsKey(tile) && tiles.Count >= LearnedCap)
            tiles.Remove(Oldest(tiles));

        tiles[tile] = now + LearnedMemory;
    }

    /// <summary>Adds the tile to the mob's recent hurt and says whether enough tiles were hurt lately.</summary>
    private static bool FollowsMob(MobHazardComponent comp, EntityUid grid, Vector2i tile, TimeSpan now)
    {
        comp.RecentHurt.RemoveAll(hurt => now - hurt.At > comp.AreaWindow);
        if (!comp.RecentHurt.Exists(hurt => hurt.Grid == grid && hurt.Tile == tile))
            comp.RecentHurt.Add((grid, tile, now));

        return comp.RecentHurt.Count >= comp.AreaTiles;
    }

    private static bool HurtBySurroundings(MobHazardComponent comp, DamageSpecifier delta)
    {
        foreach (var type in comp.HurtTypes)
        {
            if (delta.DamageDict.TryGetValue(type, out var amount) && amount > 0)
                return true;
        }

        return false;
    }

    private static Vector2i Oldest(Dictionary<Vector2i, TimeSpan> tiles)
    {
        var oldest = default(Vector2i);
        var earliest = TimeSpan.MaxValue;
        foreach (var (tile, until) in tiles)
        {
            if (until >= earliest)
                continue;

            earliest = until;
            oldest = tile;
        }

        return oldest;
    }

    /// <summary>Fire, or air whose temperature or pressure would hurt the mob.</summary>
    private bool HarmfulAir(EntityUid mob, EntityUid grid, Vector2i tile)
    {
        if (_atmos.IsHotspotActive(grid, tile))
            return true;

        if (_atmos.GetTileMixture(grid, null, tile) is not { } air)
            return false;

        // As with pressure: a mob already burning or freezing flees bad air, and otherwise only a mob in tolerable
        // air avoids it, or on a frozen planet every tile would be a hazard.
        if (air.TotalMoles >= MinMoles
            && TryComp<TemperatureComponent>(mob, out var temperature)
            && HurtsAt(temperature, air.Temperature)
            && (temperature.TakingDamage
                || !(_atmos.GetTileMixture((mob, null)) is { TotalMoles: >= MinMoles } ownAir
                    && HurtsAt(temperature, ownAir.Temperature))))
            return true;

        if (!TryComp<BarotraumaComponent>(mob, out var barotrauma))
            return false;

        var pressure = air.Pressure;
        if (barotrauma.TakingDamage)
            return pressure <= Atmospherics.WarningLowPressure || pressure >= Atmospherics.WarningHighPressure;

        // Only a mob in good air avoids bad pressure, or on a vacuum rock every tile would be a hazard.
        return HurtsAt(mob, barotrauma, pressure)
            && _atmos.GetTileMixture((mob, null)) is { } own
            && !HurtsAt(mob, barotrauma, own.Pressure);
    }

    private static bool HurtsAt(TemperatureComponent temperature, float air)
    {
        return air >= temperature.HeatDamageThreshold || air <= temperature.ColdDamageThreshold;
    }

    /// <summary>Whether the pressure hurts the mob, after its suit or other protection.</summary>
    private bool HurtsAt(EntityUid mob, BarotraumaComponent barotrauma, float pressure)
    {
        return _barotrauma.GetFeltLowPressure(mob, barotrauma, pressure) <= Atmospherics.HazardLowPressure
            || _barotrauma.GetFeltHighPressure(mob, barotrauma, pressure) >= Atmospherics.HazardHighPressure;
    }

    private bool Matches(EntityUid uid, ProtoId<MobHazardSetPrototype> set)
    {
        foreach (var registration in Registrations(set))
        {
            if (EntityManager.HasComponent(uid, registration.Type))
                return true;
        }

        if (!TryComp<TileEntityEffectComponent>(uid, out var tile) || !_proto.TryIndex(set, out var proto))
            return false;

        foreach (var effect in tile.Effects)
        {
            if (proto.TileEffects.Contains(effect.GetType().Name))
                return true;
        }

        return false;
    }

    /// <summary>The set's component registrations, thread-safe for the parallel pathfinder.</summary>
    private ComponentRegistration[] Registrations(ProtoId<MobHazardSetPrototype> set)
    {
        return _sets.GetOrAdd(set, ResolveSet);
    }

    private ComponentRegistration[] ResolveSet(ProtoId<MobHazardSetPrototype> set)
    {
        var found = new List<ComponentRegistration>();
        if (_proto.TryIndex(set, out var proto))
        {
            foreach (var name in proto.Components)
            {
                if (_factory.TryGetRegistration(name, out var registration))
                    found.Add(registration);
                else
                    Log.Error($"Hazard set {set} names unknown component {name}.");
            }
        }

        return found.ToArray();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        _hazardPrototypes.Clear();
        if (args.WasModified<MobHazardSetPrototype>())
            _sets.Clear();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _learned.Clear();
        _primed.Clear();
        _loose.Clear();
    }
}

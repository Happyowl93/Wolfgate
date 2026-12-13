using Content.Server.Storage.Components;
using Content.Shared.GameTicking;
using Content.Shared.Lock;
using Content.Shared.Storage;
using Robust.Shared.Map.Components;

namespace Content.Server._WG.Numob;

/// <summary>
/// Knows the supply points of a grid: its lockers, crates and anchored storage, which mobs take healing items, ammo
/// and weapons from. The list is made once per grid, the first time one of its mobs needs something.
/// </summary>
public sealed partial class MobSupplySystem : EntitySystem
{
    private const int GridCap = 32;

    private readonly Dictionary<EntityUid, List<EntityUid>> _grids = new();
    private readonly List<EntityUid> _gone = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _grids.Clear();
    }

    /// <summary>The storage on the grid. An entry can be deleted or moved since, so check it with IsPoint.</summary>
    public List<EntityUid> GetPoints(EntityUid grid)
    {
        if (_grids.TryGetValue(grid, out var points))
            return points;

        if (_grids.Count >= GridCap)
            Sweep();

        points = new List<EntityUid>();
        var closets = EntityQueryEnumerator<EntityStorageComponent, TransformComponent>();
        while (closets.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.ParentUid == grid)
                points.Add(uid);
        }

        var shelves = EntityQueryEnumerator<StorageComponent, TransformComponent>();
        while (shelves.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.ParentUid == grid && xform.Anchored)
                points.Add(uid);
        }

        _grids[grid] = points;
        return points;
    }

    /// <summary>Whether the entity is a storage standing on a grid.</summary>
    public bool IsPoint(EntityUid uid, TransformComponent? xform = null)
    {
        if (!Resolve(uid, ref xform, false) || !HasComp<MapGridComponent>(xform.ParentUid))
            return false;

        return HasComp<EntityStorageComponent>(uid) || xform.Anchored && HasComp<StorageComponent>(uid);
    }

    /// <summary>
    /// Whether the mob may take from the storage: it is unlocked, or it stands on the mob's home grid.
    /// </summary>
    public bool MayUse(EntityUid mob, EntityUid point)
    {
        return !IsLocked(point)
            || TryComp<MobLeashComponent>(mob, out var leash)
            && leash.HomeGrid != null
            && leash.HomeGrid == Transform(point).GridUid;
    }

    /// <summary>Whether the storage has a lock that is locked.</summary>
    public bool IsLocked(EntityUid point)
    {
        return TryComp<LockComponent>(point, out var locked) && locked.Locked;
    }

    /// <summary>Forgets grids that no longer exist.</summary>
    private void Sweep()
    {
        _gone.Clear();
        foreach (var grid in _grids.Keys)
        {
            if (!Exists(grid))
                _gone.Add(grid);
        }

        foreach (var grid in _gone)
        {
            _grids.Remove(grid);
        }
    }
}

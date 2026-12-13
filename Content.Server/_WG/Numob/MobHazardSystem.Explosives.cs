using System.Numerics;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Explosion.Components;
using Robust.Shared.Containers;

namespace Content.Server._WG.Numob;

public sealed partial class MobHazardSystem
{
    [Dependency] private SharedContainerSystem _container = default!;

    private static readonly TimeSpan BlastRefresh = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan BlastWarnEvery = TimeSpan.FromSeconds(1);

    private readonly Dictionary<EntityUid, TimeSpan> _primed = new();
    private readonly List<(EntityUid Grid, Vector2 Position)> _loose = new();
    private readonly List<EntityUid> _primedGone = new();
    private readonly List<(EntityUid Uid, TimeSpan Warn)> _primedWarned = new();
    private TimeSpan _nextBlast;

    private void InitializeExplosives()
    {
        SubscribeLocalEvent<ExplosiveComponent, ActiveTimerTriggerEvent>(OnPrimed);
    }

    private void OnPrimed(Entity<ExplosiveComponent> ent, ref ActiveTimerTriggerEvent args)
    {
        _primed.TryAdd(ent, TimeSpan.Zero);
    }

    /// <summary>Whether the tile is within the mob's blast range of a primed explosive lying loose.</summary>
    private bool InBlast(MobHazardComponent mob, EntityUid grid, Vector2i tile)
    {
        if (!mob.Explosives || _loose.Count == 0)
            return false;

        var centre = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
        foreach (var (looseGrid, position) in _loose)
        {
            if (looseGrid == grid && (position - centre).LengthSquared() <= mob.BlastRange * mob.BlastRange)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Tracks where each primed explosive lies loose, and has the mobs that know explosives plan again.
    /// </summary>
    private void UpdateExplosives(TimeSpan now)
    {
        if (_primed.Count == 0 && _loose.Count == 0 || now < _nextBlast)
            return;

        _nextBlast = now + BlastRefresh;
        _loose.Clear();
        _primedGone.Clear();
        _primedWarned.Clear();
        foreach (var (uid, warn) in _primed)
        {
            if (TerminatingOrDeleted(uid) || !HasComp<ActiveTimerTriggerComponent>(uid))
            {
                _primedGone.Add(uid);
                continue;
            }

            // One still in a hand counts for nothing, or the mob about to throw it would run from it.
            var xform = Transform(uid);
            if (_container.IsEntityInContainer(uid) || xform.GridUid is not { } grid)
                continue;

            var map = _transform.GetMapCoordinates(uid, xform);
            _loose.Add((grid, _transform.ToCoordinates(grid, map).Position));
            if (now < warn)
                continue;

            _primedWarned.Add((uid, now + BlastWarnEvery));
            var query = EntityQueryEnumerator<MobHazardComponent, MobSensesComponent, TransformComponent>();
            while (query.MoveNext(out var near, out var hazard, out var senses, out var nearXform))
            {
                if (hazard.Explosives
                    && nearXform.MapID == map.MapId
                    && (_transform.GetMapCoordinates(near, nearXform).Position - map.Position).Length() <= hazard.BlastRange)
                    senses.Rethink = true;
            }
        }

        foreach (var (uid, warn) in _primedWarned)
        {
            _primed[uid] = warn;
        }

        foreach (var uid in _primedGone)
        {
            _primed.Remove(uid);
        }
    }
}

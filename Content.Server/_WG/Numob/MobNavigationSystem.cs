using System.Numerics;
using Content.Shared.GameTicking;
using Content.Server.Shuttles.Components;
using Content.Server._WG.Performance;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>
/// Walks mobs between grids docked together: a goal on another grid is reached leg by leg through the docking ports,
/// each leg pathed on one grid, instead of a straight line into whatever stands between.
/// </summary>
public sealed class MobNavigationSystem : EntitySystem
{
    [Dependency] private WGDockIndexSystem _index = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private MobJobSystem _jobs = default!;

    /// <summary>The destination stays relative to its owner, even while steering walks to a port.</summary>
    internal readonly record struct DockRoute(EntityCoordinates Destination, EntityUid Port, EntityUid Mate, EntityCoordinates Waypoint);

    private readonly Dictionary<EntityUid, DockRoute> _crossings = new();
    private readonly List<EntityUid> _stale = new();
    private const int MaxReachGrids = 8;
    private readonly Queue<(EntityUid Grid, EntityUid First)> _queue = new();
    private readonly HashSet<EntityUid> _reached = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _crossings.Clear());
    }

    internal bool Connected(DockRoute route)
    {
        return route.Destination.IsValid(EntityManager) && !TerminatingOrDeleted(route.Mate)
            && CompOrNull<DockingComponent>(route.Port)?.DockedWith == route.Mate;
    }

    internal void Started(EntityUid mob, DockRoute route) => _crossings[mob] = route;

    internal void Ended(EntityUid mob, DockRoute route)
    {
        if (_crossings.TryGetValue(mob, out var current) && current == route)
            _crossings.Remove(mob);
    }

    /// <summary>Cancel a port approach or direct crossing when its connection is lost.</summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _stale.Clear();
        foreach (var (mob, route) in _crossings)
        {
            if (TerminatingOrDeleted(mob) || !Connected(route))
                _stale.Add(mob);
        }

        foreach (var mob in _stale)
        {
            if (_crossings.Remove(mob))
                _jobs.DropPlan(mob);
        }
    }

    /// <summary>Find the first crossing on a shortest chain of currently connected grids.</summary>
    public bool TryNextGrid(EntityUid start, EntityUid destination, out EntityUid first)
    {
        first = default;
        _queue.Clear();
        _reached.Clear();
        _queue.Enqueue((start, start));
        _reached.Add(start);
        for (var i = 0; i < MaxReachGrids && _queue.TryDequeue(out var leg); i++)
        {
            if (_index.DocksOn(leg.Grid) is not { } docks)
                continue;

            foreach (var dock in docks)
            {
                if (CompOrNull<DockingComponent>(dock)?.DockedWith is not { } mate || TerminatingOrDeleted(mate)
                    || Transform(mate).GridUid is not { } next || !_reached.Add(next))
                    continue;

                var hop = leg.Grid == start ? next : leg.First;
                if (next == destination)
                {
                    first = hop;
                    return true;
                }

                _queue.Enqueue((next, hop));
            }
        }

        return false;
    }

    /// <summary>
    /// The next place to walk to on the way to <paramref name="destination"/>: on another grid docked to the mob's, this
    /// grid's port, then a point <paramref name="reach"/> inside the other grid past its port. Anywhere else the
    /// destination itself.
    /// </summary>
    public EntityCoordinates Waypoint(EntityUid mob, EntityCoordinates destination, float reach)
    {
        if (_crossings.TryGetValue(mob, out var route) && route.Destination.Equals(destination) && Connected(route))
            return route.Waypoint;

        return PlanLeg(mob, destination, reach, out _);
    }

    internal EntityCoordinates PlanLeg(EntityUid mob, EntityCoordinates destination, float reach, out DockRoute? route)
    {
        route = null;
        if (Transform(mob).GridUid is not { } here || _transform.GetGrid(destination) is not { } there || here == there)
            return destination;

        if (!TryNextGrid(here, there, out var next))
            return destination;

        var position = _transform.GetWorldPosition(mob);
        EntityUid? ours = null;
        EntityUid? theirs = null;
        var best = float.MaxValue;
        if (_index.DocksOn(here) is not { } docks)
            return destination;

        foreach (var dock in docks)
        {
            if (CompOrNull<DockingComponent>(dock)?.DockedWith is not { } mate || TerminatingOrDeleted(mate) || Transform(mate).GridUid != next)
                continue;

            var distance = (_transform.GetWorldPosition(dock) - position).LengthSquared();
            if (distance >= best)
                continue;

            best = distance;
            ours = dock;
            theirs = mate;
        }

        if (ours is not { } port || theirs is not { } other)
            return destination;

        var waypoint = Crossing(port, other, next, best, reach);
        route = new DockRoute(destination, port, other, waypoint);
        return waypoint;
    }

    private EntityCoordinates Crossing(EntityUid port, EntityUid other, EntityUid next, float best, float reach)
    {
        // This side's port first.
        if (best > (reach + 0.5f) * (reach + 0.5f))
            return Transform(port).Coordinates;

        // Then across: far enough past the other port that arriving there means standing on the other grid.
        var from = _transform.GetWorldPosition(port);
        var to = _transform.GetWorldPosition(other);
        var axis = to - from;
        if (axis.LengthSquared() < 0.01f)
            return Transform(other).Coordinates;

        var inside = to + Vector2.Normalize(axis) * reach;
        return _transform.ToCoordinates(next, new MapCoordinates(inside, Transform(next).MapID));
    }

}

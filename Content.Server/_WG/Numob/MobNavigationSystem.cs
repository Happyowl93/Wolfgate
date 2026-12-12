using System.Numerics;
using Content.Server.Shuttles.Components;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>
/// Walks mobs between grids docked together: a goal on another grid is reached leg by leg through the docking ports,
/// each leg pathed on one grid, instead of a straight line into whatever stands between.
/// </summary>
public sealed class MobNavigationSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly HashSet<Entity<DockingComponent>> _docks = new();

    /// <summary>
    /// The next place to walk to on the way to <paramref name="destination"/>: on another grid docked to the mob's, this
    /// grid's port, then a point <paramref name="reach"/> inside the other grid past its port. Anywhere else the
    /// destination itself.
    /// </summary>
    public EntityCoordinates Waypoint(EntityUid mob, EntityCoordinates destination, float reach)
    {
        if (Transform(mob).GridUid is not { } here || _transform.GetGrid(destination) is not { } there || here == there)
            return destination;

        var position = _transform.GetWorldPosition(mob);
        EntityUid? ours = null;
        EntityUid? theirs = null;
        var best = float.MaxValue;
        _docks.Clear();
        _lookup.GetChildEntities(here, _docks);
        foreach (var dock in _docks)
        {
            if (dock.Comp.DockedWith is not { } mate || TerminatingOrDeleted(mate) || Transform(mate).GridUid != there)
                continue;

            var distance = (_transform.GetWorldPosition(dock.Owner) - position).LengthSquared();
            if (distance >= best)
                continue;

            best = distance;
            ours = dock.Owner;
            theirs = mate;
        }

        if (ours is not { } port || theirs is not { } other)
            return destination;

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
        return _transform.ToCoordinates(there, new MapCoordinates(inside, Transform(there).MapID));
    }

    /// <summary>Whether <see cref="Waypoint"/> would send the mob through a port rather than straight to the destination.</summary>
    public bool CrossesDock(EntityUid mob, EntityCoordinates destination, float reach, out EntityCoordinates waypoint)
    {
        waypoint = Waypoint(mob, destination, reach);
        return !waypoint.Equals(destination);
    }
}

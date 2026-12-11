using System.Numerics;
using Content.Shared.NPC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._WG.Numob;

/// <summary>Moves the positions a mob remembers along with the ship it stands on.</summary>
public sealed partial class MobCarrySystem : EntitySystem
{
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobHiveSystem _hive = default!;
    [Dependency] private MobSearchSystem _search = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float MoveTolerance = 0.01f;
    private const double TurnTolerance = 0.001;
    private const float Margin = 1f;

    private Dictionary<EntityUid, GridPose> _poses = new();
    private Dictionary<EntityUid, GridPose> _next = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _next.Clear();
        if (!_ai.Running)
        {
            _poses.Clear();
            return;
        }

        var query = EntityQueryEnumerator<MobSensesComponent, TransformComponent, ActiveNPCComponent>();
        while (query.MoveNext(out var uid, out var senses, out var xform, out _))
        {
            if (xform.GridUid is not { } grid)
                continue;

            if (!_next.TryGetValue(grid, out var pose))
            {
                pose = Read(grid);
                _next[grid] = pose;
                if (pose.Moved)
                {
                    _search.Carry(grid, this, pose);
                    _hive.Carry(grid, this, pose);
                }
            }

            if (pose.Moved)
                Carry(uid, senses, pose);
        }

        (_poses, _next) = (_next, _poses);
    }

    /// <summary>Reads the grid's pose and, if it moved since last tick, how to carry points with it.</summary>
    private GridPose Read(EntityUid grid)
    {
        var (position, rotation) = _transform.GetWorldPositionRotation(grid);
        var pose = new GridPose(position, rotation, default, default, Box2.Empty, MapId.Nullspace, false);
        if (!_poses.TryGetValue(grid, out var old)
            || (old.Position - position).LengthSquared() < MoveTolerance * MoveTolerance
            && Math.Abs((old.Rotation - rotation).Theta) < TurnTolerance
            || !TryComp<MapGridComponent>(grid, out var map))
            return pose;

        Matrix3x2.Invert(Matrix3Helpers.CreateTransform(old.Position, old.Rotation), out var toLocal);
        return pose with
        {
            ToLocal = toLocal,
            ToWorld = Matrix3Helpers.CreateTransform(position, rotation),
            Bounds = map.LocalAABB.Enlarged(Margin),
            Map = Transform(grid).MapID,
            Moved = true,
        };
    }

    /// <summary>Carries every position the mob remembers, and turns its pack base with the grid.</summary>
    private void Carry(EntityUid uid, MobSensesComponent senses, GridPose pose)
    {
        Carry(ref senses.ThreatPosition, pose);
        Carry(ref senses.AlertPosition, pose);
        Carry(ref senses.NoPathPosition, pose);
        Carry(ref senses.HostilePosition, pose);
        Carry(ref senses.LastSeenPosition, pose);
        Carry(ref senses.GlancePosition, pose);

        foreach (var known in senses.Known)
        {
            Carry(ref known.Position, pose);
            Carry(ref known.SeenPosition, pose);
        }

        if (TryComp<MobWaryComponent>(uid, out var wary))
            Carry(ref wary.ThreatPosition, pose);

        if (TryComp<MobMoraleComponent>(uid, out var morale))
            Carry(ref morale.FleeFrom, pose);

        if (TryComp<MobCommsComponent>(uid, out var comms) && comms.Pending is { } report)
            Carry(ref report.Position, pose);

        if (TryComp<MobLurkComponent>(uid, out var lurk))
            Carry(ref lurk.Target, pose);

        if (TryComp<MobPackComponent>(uid, out var pack) && Carry(ref pack.Slot, pose))
            pack.Base += pose.Rotation - _poses[Transform(uid).GridUid!.Value].Rotation;
    }

    /// <summary>Moves a remembered point with the ship when it lies on that ship.</summary>
    public bool Carry(ref MapCoordinates point, GridPose pose)
    {
        if (point.MapId != pose.Map)
            return false;

        var local = Vector2.Transform(point.Position, pose.ToLocal);
        if (!pose.Bounds.Contains(local))
            return false;

        point = new MapCoordinates(Vector2.Transform(local, pose.ToWorld), point.MapId);
        return true;
    }
}

/// <summary>Where a ship is this tick, and how to carry a point from where it was last tick.</summary>
public readonly record struct GridPose(
    Vector2 Position,
    Angle Rotation,
    Matrix3x2 ToLocal,
    Matrix3x2 ToWorld,
    Box2 Bounds,
    MapId Map,
    bool Moved);

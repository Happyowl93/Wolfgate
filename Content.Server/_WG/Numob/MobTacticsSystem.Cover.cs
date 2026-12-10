using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Content.Shared.NPC;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>The kind of cover point to look for, in the order of MobDecisionKind's pick and fail entries.</summary>
public enum CoverPointMode : byte
{
    Cover,
    Flank,
    Approach,
    Fire,
    Clear,
    Wait,
}

/// <summary>Score weights a cover point search takes from its operator.</summary>
/// <param name="SideBonus">Score a flanker gets for a point on the side its squad gave it.</param>
/// <param name="LaneWeight">Score lost per tile a line holder's fire point is off its lane.</param>
/// <param name="SharedPathWeight">Score lost per path tile a squad mate is already walking.</param>
public readonly record struct CoverPickWeights(float SideBonus, float LaneWeight, float SharedPathWeight);

/// <summary>A cover point search's result: where to go, the path there, and whether it is a new pick or staying put.</summary>
public readonly record struct CoverPick(EntityCoordinates Target, PathResultEvent? Path, bool Picked);

public sealed partial class MobTacticsSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private MobCoverSystem _cover = default!;
    [Dependency] private MobOrderSystem _order = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobSquadSystem _squad = default!;

    /// <summary>Scores tiles near the mob or its hostile and paths to the best point for the mode, or null.</summary>
    public async Task<CoverPick?> PickCoverPoint(EntityUid owner, CoverPointMode mode, CoverPickWeights weights,
        NPCBlackboard blackboard, CancellationToken cancelToken)
    {
        if (!TryComp<MobCoverComponent>(owner, out var cover)
            || !_senses.TryGetThreatPosition(owner, out var threat))
            return null;

        MobFlankComponent? flank = null;
        if (mode is CoverPointMode.Flank or CoverPointMode.Approach && !TryComp(owner, out flank))
            return null;

        var xform = Transform(owner);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return null;

        var own = _transform.GetMapCoordinates(owner, xform);
        var ownTile = _map.LocalToTile(gridUid, grid, xform.Coordinates);
        var now = _timing.CurTime;
        var sensed = _senses.Sense(owner);
        var beams = _cover.FiresBeams(sensed != null && now < sensed.ThreatUntil ? sensed.Threat : sensed?.Hostile);
        var others = new List<MapCoordinates>();
        if (mode is not (CoverPointMode.Fire or CoverPointMode.Clear or CoverPointMode.Wait))
            _senses.GetGunThreats(owner, threat, cover.MaxThreats, others);

        MobAimComponent? aim = null;
        var clear = mode == CoverPointMode.Clear;
        if (clear && !TryComp(owner, out aim))
            return null;

        var peek = clear && _senses.Sense(owner) is { Guns: > 0 };

        if (mode is CoverPointMode.Flank or CoverPointMode.Fire or CoverPointMode.Clear && !_order.CanMove(owner))
        {
            if (clear || mode == CoverPointMode.Fire)
                _order.StartWait(owner);

            return null;
        }

        var stay = false;
        var onHazard = _hazard.IsHazard(owner, xform.Coordinates);

        switch (mode)
        {
            case CoverPointMode.Cover:
                stay = !onHazard && !_cover.IsExposed(threat, own, beams);
                if (stay && (others.Count == 0 || now < cover.NextSearch || HiddenFromAll(others, own, cover.Margin)))
                    return new CoverPick(xform.Coordinates, null, false);

                if (now < cover.NextSearch)
                    return null;

                cover.NextSearch = now + cover.SearchCooldown;
                break;
            case CoverPointMode.Flank:
                if (now < flank!.NextFlank || now < flank.NextSearch)
                    return null;

                if (TryComp<MobSquadComponent>(owner, out var flankSquad)
                    && flankSquad.Role is not (MobSquadRole.None or MobSquadRole.Flank))
                    return null;

                flank.NextSearch = now + cover.SearchCooldown;
                break;
            case CoverPointMode.Approach:
                if (now < flank!.RushUntil)
                    return null;

                flank.RushUntil = now + cover.SearchCooldown;
                break;
            case CoverPointMode.Fire:
                if (now < cover.NextFireSearch)
                    return null;

                cover.NextFireSearch = now + cover.FireCooldown;
                break;
            case CoverPointMode.Clear:
                if (now < cover.NextClearSearch)
                    return null;

                cover.NextClearSearch = now + cover.ClearCooldown;
                break;
            case CoverPointMode.Wait:
                if (!onHazard && !_cover.IsExposed(threat, own, beams))
                    return new CoverPick(xform.Coordinates, null, false);

                if (now < cover.NextSearch)
                    return null;

                cover.NextSearch = now + cover.SearchCooldown;
                break;
        }

        var threatLocal = _transform.ToCoordinates(gridUid, threat).Position;
        var ownLocal = _transform.ToCoordinates(gridUid, own).Position;
        var ownBearing = ownLocal - threatLocal;
        var ownThreatDistance = ownBearing.Length();
        var minDistance = MathF.Max(cover.MinThreatDistance, ownThreatDistance - cover.MaxAdvance);
        var candidates = new List<(float Score, Vector2i Tile, EntityCoordinates Coordinates)>();
        TryComp<MobSquadComponent>(owner, out var squad);
        var squadPath = GatherSquadPaths(owner);
        var fire = mode == CoverPointMode.Fire;
        var radius = fire ? (int) MathF.Ceiling(cover.MinThreatDistance + _ai.FireBand(owner, cover.FireBand)) : flank?.Radius ?? cover.Radius;
        var centre = fire ? _map.LocalToTile(gridUid, grid, _transform.ToCoordinates(gridUid, threat)) : ownTile;
        var stride = fire ? cover.FireStride : 1;
        var maxRays = fire ? cover.FireRays : cover.Rays;
        var keep = cover.LastPickGrid == gridUid && cover.LastPickMode == mode && now - cover.LastPickAt < cover.KeepTime;
        var avoid = new List<Vector2>();
        _cover.GetAvoid(owner, gridUid, own, radius + cover.SpreadRadius, avoid);
        var shooters = new List<Vector2>();
        _cover.GetShooters(owner, gridUid, own, radius + cover.SpreadRadius, shooters);
        var pathLimit = mode switch
        {
            CoverPointMode.Flank or CoverPointMode.Fire => MathF.Min(cover.MinThreatDistance, ownThreatDistance - 0.5f),
            CoverPointMode.Clear => MathF.Min(cover.ClearPathDistance, ownThreatDistance - 0.5f),
            CoverPointMode.Approach => 0f,
            _ => ownThreatDistance - cover.MaxAdvance - 0.5f,
        };

        if (fire && !onHazard && FiresFromHere(owner, own, threat, ownThreatDistance, radius))
        {
            _ai.Log(owner, MobDecisionKind.FirePick, own, 0f);
            return new CoverPick(xform.Coordinates, null, false);
        }

        var attempts = mode == CoverPointMode.Cover && !stay ? 2 : 1;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt == 1)
            {
                radius = (int) MathF.Ceiling(radius * cover.FallbackScale);
                stride = 2;
                maxRays /= 2;
                candidates.Clear();
            }

            for (var dx = -radius; dx <= radius; dx++)
            {
                for (var dy = -radius; dy <= radius; dy++)
                {
                    var tile = centre + new Vector2i(dx, dy);
                    var kept = keep && tile == cover.LastPickTile;
                    if (tile == ownTile || stride > 1 && !kept && (dx % stride != 0 || dy % stride != 0))
                        continue;

                    var coordinates = _map.GridTileToLocal(gridUid, grid, tile);
                    var distance = (coordinates.Position - ownLocal).Length();
                    var toThreat = threatLocal - coordinates.Position;
                    var threatDistance = toThreat.Length();
                    if (!fire && distance > radius)
                        continue;

                    float score;

                    switch (mode)
                    {
                        case CoverPointMode.Flank:
                            if (threatDistance < cover.MinThreatDistance || threatDistance > ownThreatDistance + flank!.MaxRetreat)
                                continue;

                            var cos = Vector2.Dot(-toThreat, ownBearing) / (threatDistance * ownThreatDistance);
                            var angle = MathHelper.RadiansToDegrees(MathF.Acos(Math.Clamp(cos, -1f, 1f)));
                            if (angle < flank.MinAngle || angle > flank.MaxAngle)
                                continue;

                            var peak = MathF.Max(0f, 1f - MathF.Abs(angle - flank.IdealAngle) / flank.AngleFalloff);
                            score = flank.AngleWeight * flank.IdealAngle * peak - distance;
                            if (squad is { Role: MobSquadRole.Flank }
                                && MathF.Sign(ownBearing.X * -toThreat.Y - ownBearing.Y * -toThreat.X) == squad.FlankSide)
                                score += weights.SideBonus;
                            break;
                        case CoverPointMode.Approach:
                            if (threatDistance > ownThreatDistance - flank!.ApproachGain || threatDistance < flank.ApproachMinDistance)
                                continue;

                            score = -threatDistance;
                            break;
                        case CoverPointMode.Fire:
                            if (threatDistance < MathF.Min(cover.MinThreatDistance, ownThreatDistance)
                                || threatDistance > radius)
                                continue;

                            score = -distance - LaneMiss(squad, threat, coordinates, weights.LaneWeight);
                            break;
                        case CoverPointMode.Clear:
                            if (threatDistance < MathF.Min(cover.MinThreatDistance, ownThreatDistance))
                                continue;

                            score = -distance;
                            break;
                        case CoverPointMode.Wait:
                            if (threatDistance < ownThreatDistance - 1f)
                                continue;

                            score = -distance;
                            break;
                        default:
                            if (threatDistance < minDistance)
                                continue;

                            score = -distance;
                            break;
                    }

                    if (!IsFree(coordinates)
                        || _cover.IsClaimed(gridUid, tile, owner)
                        || _hazard.IsHazard(owner, gridUid, tile))
                        continue;

                    foreach (var other in avoid)
                    {
                        if ((other - coordinates.Position).Length() <= cover.SpreadRadius)
                            score -= cover.SpreadWeight;
                    }

                    foreach (var shooter in shooters)
                    {
                        if (SegmentDistance(shooter, ownLocal, coordinates.Position) <= cover.FireLineClearance
                            || SegmentsCross(ownLocal, coordinates.Position, shooter, threatLocal))
                            score -= cover.PathFireLineWeight;

                        if (mode != CoverPointMode.Cover
                            && (SegmentDistance(coordinates.Position, shooter, threatLocal) <= cover.FireLineClearance
                                || SegmentDistance(shooter, coordinates.Position, threatLocal) <= cover.FireLineClearance))
                            score -= cover.FireLineWeight;
                    }

                    score -= cover.DangerWeight * _cover.GetDanger(gridUid, tile, cover.DangerMemory);
                    if (kept)
                        score += cover.KeepBonus;

                    candidates.Add((score, tile, coordinates));
                }
            }

            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
            var rays = Math.Min(maxRays, candidates.Count);
            if (clear)
            {
                var open = new List<(float Score, Vector2i Tile, EntityCoordinates Coordinates)>();
                for (var i = 0; i < rays && open.Count < cover.MaxPaths * 2; i++)
                {
                    var (score, tile, coordinates) = candidates[i];
                    var point = _transform.ToMapCoordinates(coordinates);
                    if (!_cover.IsExposed(threat, point)
                        || _senses.AllyInFireLine(owner, point, threat, aim!.FireLineRange, aim.FireLineSpread, aim.FireLineBody))
                        continue;

                    if (peek && HasCoverBeside(gridUid, grid, tile, threat))
                        score += cover.ClearCoverBonus;

                    open.Add((score, tile, coordinates));
                }

                open.Sort((a, b) => b.Score.CompareTo(a.Score));
                (float Total, Vector2i Tile, EntityCoordinates Coordinates, PathResultEvent Path)? clearest = null;
                for (var i = 0; i < open.Count && i < cover.MaxPaths; i++)
                {
                    var (score, tile, coordinates) = open[i];
                    var path = await _pathfinding.GetPath(owner, xform.Coordinates, coordinates, 0.5f, cancelToken, _pathfinding.GetFlags(blackboard));
                    if (cancelToken.IsCancellationRequested)
                        return null;

                    if (path.Result != PathResult.Path
                        || pathLimit > 0f && _senses.PathApproaches(path, threat, pathLimit)
                        || _windowCare.PathBreaksVentingWindow(owner, path))
                        continue;

                    var total = score - cover.PathFireLineWeight * PathCrossings(path, gridUid, shooters, ownLocal, threatLocal, cover.FireLineClearance)
                        - weights.SharedPathWeight * SharedNodes(path, squadPath);
                    if (total >= -cover.MaxMoveCost && (clearest == null || total > clearest.Value.Total))
                        clearest = (total, tile, coordinates, path);
                }

                if (clearest is { } cleared)
                {
                    _ai.Log(owner, MobDecisionKind.ClearPick, _transform.ToMapCoordinates(cleared.Coordinates), cleared.Total);
                    return new CoverPick(cleared.Coordinates, cleared.Path, true);
                }

                break;
            }

            var paths = 0;
            (float Total, Vector2i Tile, EntityCoordinates Coordinates, PathResultEvent Path)? best = null;
            var partial = new bool[rays];
            var passes = others.Count > 0 && !stay ? 2 : 1;
            // Points hidden from only the main threat are a fallback, tried when none is hidden from all.
            for (var pass = 0; pass < passes && (pass == 0 || best == null); pass++)
            {
                for (var i = 0; i < rays && paths < cover.MaxPaths; i++)
                {
                    var (score, tile, coordinates) = candidates[i];
                    var point = _transform.ToMapCoordinates(coordinates);
                    if (pass == 1)
                    {
                        if (!partial[i])
                            continue;
                    }
                    else
                    {
                        if (fire
                            ? !_cover.IsExposed(threat, point)
                            : !_cover.IsHidden(threat, point, cover.Margin, beams))
                            continue;

                        if (!HiddenFromAll(others, point, cover.Margin))
                        {
                            partial[i] = true;
                            continue;
                        }
                    }

                    paths++;
                    var path = await _pathfinding.GetPath(owner, xform.Coordinates, coordinates, 0.5f, cancelToken, _pathfinding.GetFlags(blackboard));
                    if (cancelToken.IsCancellationRequested)
                        return null;

                    if (path.Result != PathResult.Path
                        || pathLimit > 0f && _senses.PathApproaches(path, threat, pathLimit)
                        || _windowCare.PathBreaksVentingWindow(owner, path)
                        || fire && NeedsSmash(path))
                        continue;

                    var total = score - cover.PathFireLineWeight * PathCrossings(path, gridUid, shooters, ownLocal, threatLocal, cover.FireLineClearance)
                        - weights.SharedPathWeight * SharedNodes(path, squadPath);
                    if (total >= -cover.MaxMoveCost && (best == null || total > best.Value.Total))
                        best = (total, tile, coordinates, path);
                }
            }

            if (best is { } picked)
            {
                _ai.Log(owner, MobDecisionKind.CoverPick + (byte) mode, _transform.ToMapCoordinates(picked.Coordinates), picked.Total);
                return new CoverPick(picked.Coordinates, picked.Path, true);
            }
        }

        if (stay)
            return new CoverPick(xform.Coordinates, null, false);

        _ai.Log(owner, MobDecisionKind.CoverFail + (byte) mode, own);
        if (mode == CoverPointMode.Fire)
            cover.NextFireSearch = now + cover.FireFailCooldown;

        if (clear || mode == CoverPointMode.Fire)
            _order.StartWait(owner);

        if (mode == CoverPointMode.Approach)
            flank!.RushUntil = now + flank.RushCommit;
        else if (mode == CoverPointMode.Cover)
        {
            cover.NoCoverUntil = now + cover.NoCoverHold;
            _bark.TryBark(owner, MobBarkKind.NoCover);
        }

        return null;
    }

    /// <summary>Whether the path has to break through something solid, such as a grille or window.</summary>
    private static bool NeedsSmash(PathResultEvent path)
    {
        foreach (var node in path.Path)
        {
            if (node.Data.Damage > 0f
                && (node.Data.CollisionLayer & (int) CollisionGroup.Impassable) != 0
                && (node.Data.Flags & PathfindingBreadcrumbFlag.Door) == 0)
                return true;
        }

        return false;
    }

    /// <summary>Whether the mob stands in its gun's band with a clear shot, so it fires from where it is.</summary>
    private bool FiresFromHere(EntityUid owner, MapCoordinates own, MapCoordinates threat, float threatDistance, float radius)
    {
        if (threatDistance > radius
            || _senses.Sense(owner) is not { Hostile: { } hostile, HostileVisible: true }
            || !_ai.HasClearShot(owner, hostile)
            || !_cover.IsExposed(threat, own))
            return false;

        if (TryComp<MobKeepDistanceComponent>(owner, out var keep)
            && threatDistance < _ai.KeepDistance(owner, keep))
            return false;

        return !TryComp<MobAimComponent>(owner, out var aim)
            || !_senses.AllyInFireLine(owner, own, threat, aim.FireLineRange, aim.FireLineSpread, aim.FireLineBody);
    }

    /// <summary>Notes the picked point so the next search of this mode keeps it unless a point is clearly better.</summary>
    public void Remember(Entity<MobCoverComponent> mob, CoverPointMode mode, EntityCoordinates target)
    {
        if (_transform.GetGrid(target) is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return;

        mob.Comp.LastPickGrid = grid;
        mob.Comp.LastPickTile = _map.LocalToTile(grid, gridComp, target);
        mob.Comp.LastPickMode = mode;
        mob.Comp.LastPickAt = _timing.CurTime;
    }

    /// <summary>Whether the point is hidden from every one of the threats.</summary>
    private bool HiddenFromAll(List<MapCoordinates> threats, MapCoordinates point, float margin)
    {
        foreach (var threat in threats)
        {
            if (!_cover.IsHidden(threat, point, margin))
                return false;
        }

        return true;
    }

    /// <summary>Whether a free tile next to this one is hidden from the threat.</summary>
    private bool HasCoverBeside(EntityUid gridUid, MapGridComponent grid, Vector2i tile, MapCoordinates threat)
    {
        for (var dx = -1; dx <= 1; dx++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dy == 0)
                    continue;

                var beside = _map.GridTileToLocal(gridUid, grid, tile + new Vector2i(dx, dy));
                if (IsFree(beside) && !_cover.IsExposed(threat, _transform.ToMapCoordinates(beside)))
                    return true;
            }
        }

        return false;
    }

    /// <summary>How far, sideways along the squad's line, a point is from the member's own lane.</summary>
    private float LaneMiss(MobSquadComponent? squad, MapCoordinates threat, EntityCoordinates coordinates, float laneWeight)
    {
        if (squad is not { Role: MobSquadRole.Line } || squad.LineAxis == Vector2.Zero)
            return 0f;

        var point = _transform.ToMapCoordinates(coordinates).Position - threat.Position;
        var across = new Vector2(-squad.LineAxis.Y, squad.LineAxis.X);
        return laneWeight * MathF.Abs(Vector2.Dot(point, across) - squad.LaneOffset);
    }

    /// <summary>Collects the path tiles squad mates are walking, so two members don't take the same route.</summary>
    private HashSet<Vector2i>? GatherSquadPaths(EntityUid owner)
    {
        if (!_squad.TryGetGroup(owner, out var group) || group.Members.Count < 2)
            return null;

        var tiles = new HashSet<Vector2i>();
        foreach (var member in group.Members)
        {
            if (member == owner || !TryComp<NPCSteeringComponent>(member, out var steering))
                continue;

            foreach (var node in steering.CurrentPath)
            {
                var point = _transform.ToMapCoordinates(node.Coordinates).Position;
                tiles.Add(new Vector2i((int) MathF.Floor(point.X), (int) MathF.Floor(point.Y)));
            }
        }

        return tiles;
    }

    /// <summary>How many tiles of the path squad mates are already walking.</summary>
    private int SharedNodes(PathResultEvent path, HashSet<Vector2i>? squadPath)
    {
        if (squadPath == null || squadPath.Count == 0)
            return 0;

        var shared = 0;
        foreach (var node in path.Path)
        {
            var point = _transform.ToMapCoordinates(node.Coordinates).Position;
            if (squadPath.Contains(new Vector2i((int) MathF.Floor(point.X), (int) MathF.Floor(point.Y))))
                shared++;
        }

        return shared;
    }

    /// <summary>How many path nodes, away from the mob's start, lie in an ally's line of fire on the threat.</summary>
    private int PathCrossings(PathResultEvent path, EntityUid gridUid, List<Vector2> shooters, Vector2 ownLocal, Vector2 threatLocal, float clearance)
    {
        if (shooters.Count == 0)
            return 0;

        var crossings = 0;
        foreach (var node in path.Path)
        {
            var point = _transform.ToCoordinates(gridUid, _transform.ToMapCoordinates(node.Coordinates)).Position;
            if ((point - ownLocal).Length() < clearance)
                continue;

            foreach (var shooter in shooters)
            {
                if (SegmentDistance(point, shooter, threatLocal) > clearance)
                    continue;

                crossings++;
                break;
            }
        }

        return crossings;
    }

    /// <summary>Whether segment a-b properly crosses segment c-d.</summary>
    private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        var first = Side(c, d, a) * Side(c, d, b);
        var second = Side(a, b, c) * Side(a, b, d);
        return first < 0f && second < 0f;
    }

    private static float Side(Vector2 from, Vector2 to, Vector2 point)
    {
        return (to.X - from.X) * (point.Y - from.Y) - (to.Y - from.Y) * (point.X - from.X);
    }

    /// <summary>The distance from a point to the closest point on a segment.</summary>
    private static float SegmentDistance(Vector2 point, Vector2 from, Vector2 to)
    {
        var line = to - from;
        var length = line.LengthSquared();
        if (length < 0.0001f)
            return (point - from).Length();

        var along = Math.Clamp(Vector2.Dot(point - from, line) / length, 0f, 1f);
        return (point - (from + line * along)).Length();
    }

    private bool IsFree(EntityCoordinates coordinates)
    {
        return _pathfinding.GetPoly(coordinates) is { } poly && poly.Data.IsFreeSpace;
    }
}

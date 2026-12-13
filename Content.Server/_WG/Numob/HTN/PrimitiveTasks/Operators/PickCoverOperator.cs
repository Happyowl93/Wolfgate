using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Pathfinding;
using Content.Shared.NPC;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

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

/// <summary>Scores tiles near the mob or its hostile and plans a path to the best point for the mode.</summary>
public sealed partial class PickCoverOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    private NumobSystem _ai = default!;
    private MobSquadSystem _squadSystem = default!;

    /// <summary>Score a flanker gets for a point on the side its squad gave it.</summary>
    [DataField]
    public float SideBonus = 6f;

    /// <summary>Score lost per tile a line holder's point is off its lane.</summary>
    [DataField]
    public float LaneWeight = 1f;

    /// <summary>Score lost per path tile a squad mate is already walking.</summary>
    [DataField]
    public float SharedPathWeight = 0.5f;
    private MobBarkSystem _bark = default!;
    private MobCoverSystem _cover = default!;
    private MobHazardSystem _hazard = default!;
    private MobWindowCareSystem _windowCare = default!;
    private MobOrderSystem _order = default!;
    private MobSensesSystem _senses = default!;
    private PathfindingSystem _pathfinding = default!;

    /// <summary>The pathfinder for a path request, which is counted.</summary>
    private PathfindingSystem Paths
    {
        get
        {
            _ai.Tally(NumobStat.Paths);
            return _pathfinding;
        }
    }
    private SharedMapSystem _map = default!;
    private SharedTransformSystem _transform = default!;

    /// <summary>The kind of point to pick.</summary>
    [DataField]
    public CoverPointMode Mode;

    /// <summary>Blackboard key the cover point goes in.</summary>
    [DataField]
    public string TargetKey = "TacticalCoordinates";

    /// <summary>Blackboard key the path to the cover goes in.</summary>
    [DataField]
    public string PathfindKey = NPCBlackboard.PathfindKey;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _squadSystem = sysManager.GetEntitySystem<MobSquadSystem>();
        _bark = sysManager.GetEntitySystem<MobBarkSystem>();
        _cover = sysManager.GetEntitySystem<MobCoverSystem>();
        _hazard = sysManager.GetEntitySystem<MobHazardSystem>();
        _windowCare = sysManager.GetEntitySystem<MobWindowCareSystem>();
        _order = sysManager.GetEntitySystem<MobOrderSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
        _pathfinding = sysManager.GetEntitySystem<PathfindingSystem>();
        _map = sysManager.GetEntitySystem<SharedMapSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        _ai.Tally(NumobStat.CoverPicks);
        if (!_entManager.TryGetComponent<MobCoverComponent>(owner, out var cover)
            || !_senses.TryGetThreatPosition(owner, out var threat))
            return (false, null);

        MobFlankComponent? flank = null;
        if (Mode is CoverPointMode.Flank or CoverPointMode.Approach && !_entManager.TryGetComponent(owner, out flank))
            return (false, null);

        var xform = _entManager.GetComponent<TransformComponent>(owner);
        if (xform.GridUid is not { } gridUid || !_entManager.TryGetComponent<MapGridComponent>(gridUid, out var grid))
            return (false, null);

        var own = _transform.GetMapCoordinates(owner, xform);
        if (own.MapId != threat.MapId)
            return (false, null);

        var ownTile = _map.LocalToTile(gridUid, grid, xform.Coordinates);
        var now = _timing.CurTime;
        var sensed = _senses.Sense(owner);
        var beams = _cover.FiresBeams(sensed != null && now < sensed.ThreatUntil ? sensed.Threat : sensed?.Hostile);
        var others = new List<MapCoordinates>();
        if (Mode is not (CoverPointMode.Fire or CoverPointMode.Clear or CoverPointMode.Wait))
            _senses.GetGunThreats(owner, threat, cover.MaxThreats, others);

        MobAimComponent? aim = null;
        var clear = Mode == CoverPointMode.Clear;
        if (clear && !_entManager.TryGetComponent(owner, out aim))
            return (false, null);

        var peek = clear && _senses.Sense(owner) is { Guns: > 0 };

        if (Mode is CoverPointMode.Flank or CoverPointMode.Fire or CoverPointMode.Clear && !_order.CanMove(owner))
        {
            if (clear || Mode == CoverPointMode.Fire)
                _order.StartWait(owner);

            return (false, null);
        }

        var stay = false;
        var onHazard = _hazard.IsHazard(owner, xform.Coordinates);

        switch (Mode)
        {
            case CoverPointMode.Cover:
                stay = !onHazard && !_cover.IsExposed(threat, own, beams);
                if (stay && (others.Count == 0 || now < cover.NextSearch || HiddenFromAll(others, own, cover.Margin)))
                {
                    return (true, new Dictionary<string, object>
                    {
                        { TargetKey, xform.Coordinates },
                    });
                }

                if (now < cover.NextSearch)
                    return (false, null);

                cover.NextSearch = now + cover.SearchCooldown;
                break;
            case CoverPointMode.Flank:
                if (now < flank!.NextFlank || now < flank.NextSearch)
                    return (false, null);

                if (_entManager.TryGetComponent<MobSquadComponent>(owner, out var flankSquad)
                    && flankSquad.Role is not (MobSquadRole.None or MobSquadRole.Flank))
                    return (false, null);

                flank.NextSearch = now + cover.SearchCooldown;
                break;
            case CoverPointMode.Approach:
                if (now < flank!.RushUntil)
                    return (false, null);

                flank.RushUntil = now + cover.SearchCooldown;
                break;
            case CoverPointMode.Fire:
                if (now < cover.NextFireSearch)
                    return (false, null);

                cover.NextFireSearch = now + cover.FireCooldown;
                break;
            case CoverPointMode.Clear:
                if (now < cover.NextClearSearch)
                    return (false, null);

                cover.NextClearSearch = now + cover.ClearCooldown;
                break;
            case CoverPointMode.Wait:
                if (!onHazard && !_cover.IsExposed(threat, own, beams))
                {
                    return (true, new Dictionary<string, object>
                    {
                        { TargetKey, xform.Coordinates },
                    });
                }

                if (now < cover.NextSearch)
                    return (false, null);

                cover.NextSearch = now + cover.SearchCooldown;
                break;
        }

        var threatLocal = _transform.ToCoordinates(gridUid, threat).Position;
        var ownLocal = _transform.ToCoordinates(gridUid, own).Position;
        var ownBearing = ownLocal - threatLocal;
        var ownThreatDistance = ownBearing.Length();
        var minDistance = MathF.Max(cover.MinThreatDistance, ownThreatDistance - cover.MaxAdvance);
        var candidates = new List<(float Score, Vector2i Tile, EntityCoordinates Coordinates)>();
        _entManager.TryGetComponent<MobSquadComponent>(owner, out var squad);
        var squadPath = GatherSquadPaths(owner);
        var fire = Mode == CoverPointMode.Fire;
        var radius = fire
            ? (int) MathF.Ceiling(cover.MinThreatDistance + _ai.FireBand(owner, cover.FireBand))
            : flank?.Radius ?? cover.Radius;
        var centre = fire ? _map.LocalToTile(gridUid, grid, _transform.ToCoordinates(gridUid, threat)) : ownTile;
        var stride = fire ? cover.FireStride : 1;
        var maxRays = fire ? cover.FireRays : cover.Rays;
        var keep = cover.LastPickGrid == gridUid && cover.LastPickMode == Mode
            && now - cover.LastPickAt < cover.KeepTime;
        var avoid = new List<Vector2>();
        _cover.GetAvoid(owner, gridUid, own, radius + cover.SpreadRadius, avoid);
        var shooters = new List<Vector2>();
        _cover.GetShooters(owner, gridUid, own, radius + cover.SpreadRadius, shooters);
        var pathLimit = Mode switch
        {
            CoverPointMode.Flank or CoverPointMode.Fire => MathF.Min(cover.MinThreatDistance, ownThreatDistance - 0.5f),
            CoverPointMode.Clear => MathF.Min(cover.ClearPathDistance, ownThreatDistance - 0.5f),
            CoverPointMode.Approach => 0f,
            _ => ownThreatDistance - cover.MaxAdvance - 0.5f,
        };

        if (fire && !onHazard && FiresFromHere(owner, own, threat, ownThreatDistance, radius))
        {
            _ai.Record(owner, MobDecisionKind.FirePick, own, 0f);
            return (true, new Dictionary<string, object>
            {
                { TargetKey, xform.Coordinates },
            });
        }

        var attempts = Mode == CoverPointMode.Cover && !stay ? 2 : 1;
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

                    switch (Mode)
                    {
                        case CoverPointMode.Flank:
                            if (threatDistance < cover.MinThreatDistance
                                || threatDistance > ownThreatDistance + flank!.MaxRetreat)
                                continue;

                            var cos = Vector2.Dot(-toThreat, ownBearing) / (threatDistance * ownThreatDistance);
                            var angle = MathHelper.RadiansToDegrees(MathF.Acos(Math.Clamp(cos, -1f, 1f)));
                            if (angle < flank.MinAngle || angle > flank.MaxAngle)
                                continue;

                            var peak = MathF.Max(0f, 1f - MathF.Abs(angle - flank.IdealAngle) / flank.AngleFalloff);
                            score = flank.AngleWeight * flank.IdealAngle * peak - distance;
                            if (squad is { Role: MobSquadRole.Flank }
                                && MathF.Sign(ownBearing.X * -toThreat.Y - ownBearing.Y * -toThreat.X) == squad.FlankSide)
                                score += SideBonus;
                            break;
                        case CoverPointMode.Approach:
                            if (threatDistance > ownThreatDistance - flank!.ApproachGain
                                || threatDistance < flank.ApproachMinDistance)
                                continue;

                            score = -threatDistance;
                            break;
                        case CoverPointMode.Fire:
                            if (threatDistance < MathF.Min(cover.MinThreatDistance, ownThreatDistance)
                                || threatDistance > radius)
                                continue;

                            score = -distance - LaneMiss(squad, threat, coordinates);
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

                        if (Mode != CoverPointMode.Cover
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
                        || _senses.AllyInFireLine(owner, point, threat, aim!.FireLineRange, aim.FireLineSpread,
                            aim.FireLineBody)
                        // A spot with a venting window behind the hostile is no better than where the mob stands.
                        || _windowCare.Cares(owner) && _windowCare.VentingWindowOnLine(owner, point, threat, 0f))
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
                    var path = await Paths.GetPath(owner, xform.Coordinates, coordinates, 0.5f, cancelToken,
                        _pathfinding.GetFlags(blackboard));
                    if (cancelToken.IsCancellationRequested)
                        return (false, null);

                    if (path.Result != PathResult.Path
                        || pathLimit > 0f && _senses.PathApproaches(path, threat, pathLimit)
                        || _windowCare.PathBreaksVentingWindow(owner, path))
                        continue;

                    var total = score - cover.PathFireLineWeight * PathCrossings(path, gridUid, shooters, ownLocal,
                        threatLocal, cover.FireLineClearance)
                        - SharedPathWeight * SharedNodes(path, squadPath);
                    if (total >= -cover.MaxMoveCost && (clearest == null || total > clearest.Value.Total))
                        clearest = (total, tile, coordinates, path);
                }

                if (clearest is { } cleared)
                {
                    Remember(cover, gridUid, cleared.Tile, now);
                    _ai.Record(owner, MobDecisionKind.ClearPick, _transform.ToMapCoordinates(cleared.Coordinates),
                        cleared.Total);
                    return (true, new Dictionary<string, object>
                    {
                        { TargetKey, cleared.Coordinates },
                        { PathfindKey, cleared.Path },
                    });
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
                    var path = await Paths.GetPath(owner, xform.Coordinates, coordinates, 0.5f, cancelToken,
                        _pathfinding.GetFlags(blackboard));
                    if (cancelToken.IsCancellationRequested)
                        return (false, null);

                    if (path.Result != PathResult.Path
                        || pathLimit > 0f && _senses.PathApproaches(path, threat, pathLimit)
                        || _windowCare.PathBreaksVentingWindow(owner, path)
                        || fire && NeedsSmash(path))
                        continue;

                    var total = score - cover.PathFireLineWeight * PathCrossings(path, gridUid, shooters, ownLocal,
                        threatLocal, cover.FireLineClearance)
                        - SharedPathWeight * SharedNodes(path, squadPath);
                    if (total >= -cover.MaxMoveCost && (best == null || total > best.Value.Total))
                        best = (total, tile, coordinates, path);
                }
            }

            if (best is { } picked)
            {
                Remember(cover, gridUid, picked.Tile, now);
                _ai.Record(owner, MobDecisionKind.CoverPick + (byte) Mode,
                    _transform.ToMapCoordinates(picked.Coordinates), picked.Total);
                return (true, new Dictionary<string, object>
                {
                    { TargetKey, picked.Coordinates },
                    { PathfindKey, picked.Path },
                });
            }
        }

        if (stay)
        {
            return (true, new Dictionary<string, object>
            {
                { TargetKey, xform.Coordinates },
            });
        }

        _ai.Record(owner, MobDecisionKind.CoverFail + (byte) Mode, own);
        if (Mode == CoverPointMode.Fire)
            cover.NextFireSearch = now + cover.FireFailCooldown;

        if (clear || Mode == CoverPointMode.Fire)
            _order.StartWait(owner);

        if (Mode == CoverPointMode.Approach)
            flank!.RushUntil = now + flank.RushCommit;
        else if (Mode == CoverPointMode.Cover)
        {
            cover.NoCoverUntil = now + cover.NoCoverHold;
            _bark.TryBark(owner, MobBarkKind.NoCover);
        }

        return (false, null);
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
    private bool FiresFromHere(EntityUid owner, MapCoordinates own, MapCoordinates threat, float threatDistance,
        float radius)
    {
        if (threatDistance > radius
            || _senses.Sense(owner) is not { Hostile: { } hostile, HostileVisible: true }
            || !_ai.HasClearShot(owner, hostile)
            || !_cover.IsExposed(threat, own))
            return false;

        if (_entManager.TryGetComponent<MobKeepDistanceComponent>(owner, out var keep)
            && threatDistance < _ai.KeepDistance(owner, keep))
            return false;

        return !_entManager.TryGetComponent<MobAimComponent>(owner, out var aim)
            || !_senses.AllyInFireLine(owner, own, threat, aim.FireLineRange, aim.FireLineSpread, aim.FireLineBody);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, _entManager)
            || !_entManager.TryGetComponent<MobCoverComponent>(owner, out var cover)
            || _transform.GetGrid(target) is not { } gridUid
            || !_entManager.TryGetComponent<MapGridComponent>(gridUid, out var grid))
            return;

        _cover.Claim(gridUid, _map.LocalToTile(gridUid, grid, target), owner, cover.ClaimTime);
        if (Mode is CoverPointMode.Flank or CoverPointMode.Approach)
            _order.RequestSupport(owner);

        if (Mode is CoverPointMode.Flank or CoverPointMode.Fire or CoverPointMode.Clear)
        {
            _order.StartMove(owner);
            _order.EndWait(owner);
        }

        if (Mode == CoverPointMode.Flank && _entManager.TryGetComponent<MobFlankComponent>(owner, out var flank))
        {
            var cooldown = _random.NextFloat(flank.CooldownMin, flank.CooldownMax);
            flank.NextFlank = _timing.CurTime + TimeSpan.FromSeconds(cooldown);
            _bark.TryBark(owner, MobBarkKind.Flank);
        }
    }

    /// <summary>
    /// Notes the picked point so the next search of this mode keeps it unless a point is clearly better.
    /// </summary>
    private void Remember(MobCoverComponent cover, EntityUid grid, Vector2i tile, TimeSpan now)
    {
        cover.LastPickGrid = grid;
        cover.LastPickTile = tile;
        cover.LastPickMode = Mode;
        cover.LastPickAt = now;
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
    private float LaneMiss(MobSquadComponent? squad, MapCoordinates threat, EntityCoordinates coordinates)
    {
        if (squad is not { Role: MobSquadRole.Line } || squad.LineAxis == Vector2.Zero)
            return 0f;

        var point = _transform.ToMapCoordinates(coordinates).Position - threat.Position;
        var across = new Vector2(-squad.LineAxis.Y, squad.LineAxis.X);
        return LaneWeight * MathF.Abs(Vector2.Dot(point, across) - squad.LaneOffset);
    }

    /// <summary>Collects the path tiles squad mates are walking, so two members don't take the same route.</summary>
    private HashSet<Vector2i>? GatherSquadPaths(EntityUid owner)
    {
        if (!_squadSystem.TryGetGroup(owner, out var group) || group.Members.Count < 2)
            return null;

        var tiles = new HashSet<Vector2i>();
        foreach (var member in group.Members)
        {
            if (member == owner || !_entManager.TryGetComponent<NPCSteeringComponent>(member, out var steering))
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
    private int PathCrossings(PathResultEvent path, EntityUid gridUid, List<Vector2> shooters, Vector2 ownLocal,
        Vector2 threatLocal, float clearance)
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

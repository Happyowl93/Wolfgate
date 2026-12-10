using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Paths away from the threat, steered away from other known hostiles and along with the herd.</summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobPickBoltOperator : MobPointOperator
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    private MobMoraleSystem _morale = default!;
    private MobWarySystem _wary = default!;

    /// <summary>How far the mob runs, halved once if nothing is found that far.</summary>
    [DataField]
    public float Step;

    /// <summary>Headings in degrees, off straight away from the threat, tried in order.</summary>
    [DataField]
    public List<float> Angles = new();

    /// <summary>Wait before the mob looks for a point again after it finds none.</summary>
    [DataField]
    public TimeSpan FailCooldown;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _morale = sysManager.GetEntitySystem<MobMoraleSystem>();
        _wary = sysManager.GetEntitySystem<MobWarySystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var senses = EntManager.GetComponent<MobSensesComponent>(owner);
        if (Step <= 0f
            || !_wary.TryGetThreat(owner, out var threat)
            && !Senses.TryGetThreatPosition(owner, out threat)
            && !_morale.TryGetFleeFrom(owner, out threat))
            return (false, null);

        var now = _timing.CurTime;
        if (now < senses.NextRetreatSearch)
            return (false, null);

        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var own = TransformSystem.GetMapCoordinates(owner, xform);
        if (threat.MapId != own.MapId)
            return (false, null);

        var away = own.Position - threat.Position;
        var distance = away.Length();
        var direction = distance > 0.01f ? away / distance : _random.NextAngle().ToVec();
        var spread = Vector2.Zero;
        foreach (var known in senses.Known)
        {
            var off = own.Position - known.Position.Position;
            var length = off.Length();
            if (known.Position.MapId == own.MapId && length > 0.01f)
                spread += off / (length * length);
        }

        if (spread.LengthSquared() > 0.0001f)
        {
            var blended = direction + Vector2.Normalize(spread);
            if (blended.LengthSquared() > 0.0001f)
                direction = Vector2.Normalize(blended);
        }

        if (Senses.TryGetHerdCentre(owner, out var centre, out var cohesion))
        {
            var herdAway = centre - threat.Position;
            if (herdAway.Length() > 0.01f)
            {
                var blended = direction + herdAway.Normalized() * cohesion;
                if (blended.Length() > 0.01f)
                    direction = blended.Normalized();
            }
        }

        var flags = Pathfinding.GetFlags(blackboard);

        foreach (var degrees in Angles)
        {
            var heading = Angle.FromDegrees(degrees).RotateVec(direction);
            for (var step = Step; step >= Step / 2f; step /= 2f)
            {
                var point = new MapCoordinates(own.Position + heading * step, own.MapId);
                if (!Senses.CanSee(own, point))
                    continue;

                var target = Ai.ToGridCoordinates(point);
                var path = await Pathfinding.GetPath(owner, xform.Coordinates, target, 1f, cancelToken, flags);
                if (cancelToken.IsCancellationRequested)
                    return (false, null);

                if (path.Result == PathResult.Path
                    && path.Path.Count > 0
                    && !Senses.PathApproaches(path, threat, distance - 1.5f)
                    && Tactics.Safe(owner, path, target))
                    return Result(path, target);
            }
        }

        senses.NextRetreatSearch = now + FailCooldown;
        _wary.NoRetreat(owner);
        return (false, null);
    }
}

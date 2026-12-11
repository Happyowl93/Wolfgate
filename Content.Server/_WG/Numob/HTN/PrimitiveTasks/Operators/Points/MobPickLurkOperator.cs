using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Stays put when out of the lurk target's sight, else paths to a point it cannot see. With none, a branch after it
/// with <see cref="MobGiveUpOperator"/> ends the lurk.
/// </summary>
[NumobRequires(typeof(MobLurkComponent))]
public sealed partial class MobPickLurkOperator : MobPointOperator
{
    [Dependency] private IRobustRandom _random = default!;
    private MobLurkSystem _lurk = default!;

    /// <summary>How far the mob moves, halved once if nothing is found that far.</summary>
    [DataField]
    public float Step;

    /// <summary>Headings in degrees, off straight away from the target, tried in order.</summary>
    [DataField]
    public List<float> Angles = new();

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _lurk = sysManager.GetEntitySystem<MobLurkSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Step <= 0f || !_lurk.TryGetTarget(owner, out var threat))
            return (false, null);

        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var own = TransformSystem.GetMapCoordinates(owner, xform);
        if (!Senses.CanSee(own, threat))
            return Target(xform.Coordinates);

        var away = own.Position - threat.Position;
        var distance = away.Length();
        var direction = distance > 0.01f ? away / distance : _random.NextAngle().ToVec();
        var flags = Pathfinding.GetFlags(blackboard);

        foreach (var degrees in Angles)
        {
            var heading = Angle.FromDegrees(degrees).RotateVec(direction);
            for (var step = Step; step >= Step / 2f; step /= 2f)
            {
                var point = new MapCoordinates(own.Position + heading * step, own.MapId);
                if (Senses.CanSee(point, threat))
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

        return (false, null);
    }
}

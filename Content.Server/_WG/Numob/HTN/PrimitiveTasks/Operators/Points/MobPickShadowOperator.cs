using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Paths towards the pack slot, circling the target by at most Step degrees at a time. With no path, a branch after it
/// with <see cref="MobGiveUpOperator"/> makes the mob attack.
/// </summary>
[NumobRequires(typeof(MobPackComponent))]
public sealed partial class MobPickShadowOperator : MobPointOperator
{
    private MobPackSystem _pack = default!;

    /// <summary>The most degrees the mob circles the target in one move.</summary>
    [DataField]
    public float Step;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _pack = sysManager.GetEntitySystem<MobPackSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_pack.TryGetSlot(owner, out var slot, out var centre))
            return (false, null);

        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var own = TransformSystem.GetMapCoordinates(owner, xform);
        if ((slot.Position - own.Position).Length() <= 0.75f)
            return Target(xform.Coordinates);

        var flags = Pathfinding.GetFlags(blackboard);
        var toSlot = slot.Position - centre.Position;
        var ownAngle = (own.Position - centre.Position).ToAngle();
        var turn = Angle.ShortestDistance(ownAngle, toSlot.ToAngle()).Degrees;
        if (Step > 0f && Step < 90f && Math.Abs(turn) > Step)
        {
            var arc = Angle.FromDegrees(Step * Math.Sign(turn));
            var reach = toSlot.Length() / MathF.Cos((float) Angle.FromDegrees(Step).Theta);
            var arcPoint = new MapCoordinates(centre.Position + (ownAngle + arc).ToVec() * reach, slot.MapId);
            var arcTarget = Ai.ToGridCoordinates(arcPoint);
            var arcPath = await Pathfinding.GetPath(owner, xform.Coordinates, arcTarget, 1f, cancelToken, flags);
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            if (arcPath.Result == PathResult.Path && Tactics.Safe(owner, arcPath, arcTarget))
                return Result(arcPath, arcTarget);
        }

        var target = Ai.ToGridCoordinates(slot);
        var path = await Pathfinding.GetPath(owner, xform.Coordinates, target, 1f, cancelToken, flags);
        if (cancelToken.IsCancellationRequested)
            return (false, null);

        if (path.Result == PathResult.Path && Tactics.Safe(owner, path, target))
            return Result(path, target);

        return (false, null);
    }
}

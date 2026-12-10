using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Paths to the hostile. A failed path to an unseen hostile forgets it, a failed path to a seen one is remembered
/// so the mob does not retry the same spot.
/// </summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobPickAdvanceOperator : MobPointOperator
{
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>Blackboard key that tells the move to go straight at the point, for a mob moving off a grid.</summary>
    [DataField]
    public string DirectMoveKey = "DirectMoveTarget";

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Senses.Sense(owner) is not { Hostile: not null } senses || !Ai.CanReach(owner, senses.HostilePosition))
            return (false, null);

        var hostile = senses.Hostile;
        var position = senses.HostilePosition;
        if (senses.NoPath == hostile
            && senses.NoPathPosition.MapId == position.MapId
            && (senses.NoPathPosition.Position - position.Position).Length() <= 1f)
            return (false, null);

        var target = Ai.ToGridCoordinates(position);
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        if (Ai.CanMoveInSpace(owner) && (xform.GridUid is not { } ownGrid || TransformSystem.GetGrid(target) != ownGrid))
        {
            senses.NoPath = null;
            return (true, new Dictionary<string, object>
            {
                { TargetKey, target },
                { DirectMoveKey, true },
            });
        }

        var start = xform.Coordinates;
        var path = await Pathfinding.GetPath(owner, start, target, 1.5f, cancelToken, Pathfinding.GetFlags(blackboard));
        if (cancelToken.IsCancellationRequested)
            return (false, null);

        if (path.Result != PathResult.Path || !Tactics.Safe(owner, path, target))
        {
            Ai.Log(owner, MobDecisionKind.NoPath, position);
            if (!senses.HostileVisible && hostile is { } unseen)
            {
                Senses.Forget(owner, unseen);
                return (false, null);
            }

            senses.NoPath = hostile;
            senses.NoPathPosition = position;
            senses.NoPathAt = _timing.CurTime;
            return (false, null);
        }

        senses.NoPath = null;
        return Result(path, target);
    }
}

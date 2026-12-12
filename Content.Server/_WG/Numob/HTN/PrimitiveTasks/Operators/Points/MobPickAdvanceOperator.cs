using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Paths to the hostile. Planning only reports what it found (<see cref="MobSensesSystem.ReportAdvancePath"/>): the
/// senses' next update forgets an unseen hostile it only heard or was told of and found no path to, and remembers the
/// spot of any other so the mob does not retry it.
/// </summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobPickAdvanceOperator : MobPointOperator
{
    /// <summary>Blackboard key that tells the move to go straight at the point, for a mob moving off a grid.</summary>
    [DataField]
    public string DirectMoveKey = "DirectMoveTarget";

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Senses.Sense(owner) is not { Hostile: not null } senses)
            return (false, null);

        var position = Ai.ToMap(senses.HostilePosition);
        if (position.MapId == MapId.Nullspace || !Ai.CanReach(owner, position))
            return (false, null);

        var hostile = senses.Hostile;
        var noPath = Ai.ToMap(senses.NoPathPosition);
        if (senses.NoPath == hostile
            && noPath.MapId == position.MapId
            && (noPath.Position - position.Position).Length() <= 1f)
            return (false, null);

        var target = senses.HostilePosition;
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        if (Ai.CanMoveInSpace(owner) && (xform.GridUid is not { } ownGrid || TransformSystem.GetGrid(target) != ownGrid))
        {
            Senses.ReportAdvancePath(owner, hostile, target, senses.HostileVisible, true);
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

        var found = path.Result == PathResult.Path && Tactics.Safe(owner, path, target);
        Senses.ReportAdvancePath(owner, hostile, target, senses.HostileVisible, found);
        return found ? Result(path, target) : (false, null);
    }
}

using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Pathfinding;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Find the nearest safe tile without crossing another hazard.</summary>
[NumobRequires(typeof(MobHazardComponent))]
public sealed partial class MobPickEscapeOperator : MobPointOperator
{
    private MobHazardSystem _hazard = default!;

    /// <summary>How many safe tiles to try a path to, nearest first.</summary>
    [DataField]
    public int Samples;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _hazard = sysManager.GetEntitySystem<MobHazardSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        Ai.Tally(NumobStat.PointPicks);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var hazard = EntManager.GetComponent<MobHazardComponent>(owner);
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        var flags = Pathfinding.GetFlags(blackboard);
        var tries = 0;
        foreach (var target in _hazard.SafeTiles((owner, hazard), Pathfinding))
        {
            if (++tries > Samples)
                break;

            Ai.Tally(NumobStat.Paths);
            var path = await Pathfinding.GetPath(owner, xform.Coordinates, target, 0.5f, cancelToken, flags);
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            if (path.Result != PathResult.Path || path.Path.Count == 0 || Tactics.ReentersHazard((owner, hazard), path))
                continue;

            Ai.Log(owner, MobDecisionKind.Escape, TransformSystem.ToMapCoordinates(target));
            return Result(path, target);
        }

        Ai.Log(owner, MobDecisionKind.EscapeFail, TransformSystem.GetMapCoordinates(owner, xform));
        return (false, null);
    }
}

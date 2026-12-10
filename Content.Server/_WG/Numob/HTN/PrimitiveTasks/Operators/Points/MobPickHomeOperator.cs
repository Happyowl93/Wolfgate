using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Paths to the leash home when the mob is outside its leash.</summary>
[NumobRequires(typeof(MobLeashComponent))]
public sealed partial class MobPickHomeOperator : MobPointOperator
{
    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var xform = EntManager.GetComponent<TransformComponent>(owner);
        if (Ai.IsInsideLeash(owner, xform.GridUid, TransformSystem.GetMapCoordinates(owner, xform)))
            return (false, null);

        return await GoHome(owner, blackboard, cancelToken);
    }
}

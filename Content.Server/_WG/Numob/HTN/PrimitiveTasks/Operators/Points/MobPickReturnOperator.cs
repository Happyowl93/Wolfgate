using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>
/// Paths to the leash home for a mob going dormant. With no path, a branch after it with <see cref="MobGiveUpOperator"/>
/// gives the walk up.
/// </summary>
[NumobRequires(typeof(MobDormantComponent))]
public sealed partial class MobPickReturnOperator : MobPointOperator
{
    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        return GoHome(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), blackboard, cancelToken);
    }
}

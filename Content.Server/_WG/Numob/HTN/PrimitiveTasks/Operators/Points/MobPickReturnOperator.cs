using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Paths to the leash home for a mob going dormant, and gives the walk up when there is no path.</summary>
[NumobRequires(typeof(MobDormantComponent))]
public sealed partial class MobPickReturnOperator : MobPointOperator
{
    private MobDormantSystem _dormant = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _dormant = sysManager.GetEntitySystem<MobDormantSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var result = await GoHome(owner, blackboard, cancelToken);
        if (!result.Valid && !cancelToken.IsCancellationRequested)
            _dormant.NoPath(owner);

        return result;
    }
}

using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// The conjure cheat: treats the mob's wounds out of a fight with medicine from nowhere
/// (<see cref="MobItemUseComponent.ConjureTreatment"/>). Plans only for a mob that has some to conjure.
/// </summary>
[NumobRequires(typeof(MobItemUseComponent))]
public sealed partial class MobConjureTreatOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobItemUseSystem _items = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var valid = _entManager.GetComponent<MobItemUseComponent>(owner).ConjureTreatment.Count > 0;
        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((valid, null));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        _items.ConjureTreatment(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        return HTNOperatorStatus.Finished;
    }
}

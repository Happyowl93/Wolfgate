using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>A numob operator. It plans only when the mob has every component the operator requires.</summary>
public abstract partial class MobOperator : HTNOperator
{
    [Dependency] private IEntityManager _requiresEntManager = default!;

    private readonly List<Type> _required = new();

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _required.Clear();
        NumobRequirements.Collect(this, _required);
    }

    public sealed override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        foreach (var type in _required)
        {
            if (!_requiresEntManager.HasComponent(owner, type))
                return (false, null);
        }

        return await PlanMob(blackboard, cancelToken);
    }

    /// <summary>Plans the task for a mob that has every required component.</summary>
    protected virtual Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((true, null));
    }
}

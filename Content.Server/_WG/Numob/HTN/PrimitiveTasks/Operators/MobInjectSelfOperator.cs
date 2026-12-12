using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Chemistry.Components;
using Content.Server.Chemistry.EntitySystems;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Injects the mob with the hypospray in the blackboard, and rejects the hypospray when that fails.</summary>
[NumobRequires]
public sealed partial class MobInjectSelfOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private HypospraySystem _hypospray = default!;
    private MobItemUseSystem _items = default!;

    /// <summary>Blackboard key of the hypospray.</summary>
    [DataField]
    public string Key = "Item";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _hypospray = sysManager.GetEntitySystem<HypospraySystem>();
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager)
            || !_entManager.TryGetComponent<HyposprayComponent>(item, out var hypospray))
            return HTNOperatorStatus.Failed;

        if (_hypospray.TryDoInject((item, hypospray), owner, owner))
        {
            _items.Treated(owner);
            return HTNOperatorStatus.Finished;
        }

        _items.Reject(owner, item);
        return HTNOperatorStatus.Failed;
    }
}

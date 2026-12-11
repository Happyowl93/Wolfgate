using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.VendingMachines;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.VendingMachines;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;

/// <summary>Has the vending machine drop the item, waits for it and picks it up.</summary>
[NumobRequires]
public sealed partial class MobVendOperator : MobOperator
{
    private const string StartedKey = "MobVendStarted";

    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    private SharedContainerSystem _containers = default!;
    private SharedHandsSystem _hands = default!;
    private SharedInteractionSystem _interaction = default!;
    private EntityLookupSystem _lookup = default!;
    private VendingMachineSystem _vending = default!;

    /// <summary>Blackboard key of the machine.</summary>
    [DataField]
    public string TargetKey = "Vendor";

    /// <summary>Blackboard key of the prototype to buy.</summary>
    [DataField]
    public string ItemKey = "VendItem";

    /// <summary>Blackboard key the bought thing goes in, once the mob holds it.</summary>
    [DataField, NumobKey(true)]
    public string Key = "Item";

    /// <summary>How close, in tiles, the mob has to stand.</summary>
    [DataField]
    public float Reach = 1.5f;

    /// <summary>How long the machine takes to drop the item.</summary>
    [DataField]
    public TimeSpan Wait = TimeSpan.FromSeconds(2);

    /// <summary>How long after that the mob keeps looking for what dropped before it gives up.</summary>
    [DataField]
    public TimeSpan Timeout = TimeSpan.FromSeconds(8);

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _containers = sysManager.GetEntitySystem<SharedContainerSystem>();
        _hands = sysManager.GetEntitySystem<SharedHandsSystem>();
        _interaction = sysManager.GetEntitySystem<SharedInteractionSystem>();
        _lookup = sysManager.GetEntitySystem<EntityLookupSystem>();
        _vending = sysManager.GetEntitySystem<VendingMachineSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var machine, _entManager) || _entManager.Deleted(machine)
            || !blackboard.TryGetValue<string>(ItemKey, out var item, _entManager))
            return HTNOperatorStatus.Failed;

        var now = _timing.CurTime;
        if (!blackboard.TryGetValue<TimeSpan>(StartedKey, out var started, _entManager))
        {
            if (!_interaction.InRangeUnobstructed(owner, machine, Reach)
                || !_vending.TryEjectVendorItem(machine, InventoryType.Regular, item, false))
                return HTNOperatorStatus.Failed;

            blackboard.SetValue(StartedKey, now);
            return HTNOperatorStatus.Continuing;
        }

        if (now < started + Wait)
            return HTNOperatorStatus.Continuing;

        if (Dropped(machine, item) is { } bought && _hands.TryPickupAnyHand(owner, bought))
        {
            blackboard.SetValue(Key, bought);
            return HTNOperatorStatus.Finished;
        }

        return now > started + Wait + Timeout ? HTNOperatorStatus.Failed : HTNOperatorStatus.Continuing;
    }

    /// <summary>What the machine just dropped: a loose thing of that prototype beside it.</summary>
    private EntityUid? Dropped(EntityUid machine, string proto)
    {
        foreach (var near in _lookup.GetEntitiesInRange(machine, 2f))
        {
            if (_entManager.GetComponent<MetaDataComponent>(near).EntityPrototype?.ID == proto
                && !_entManager.GetComponent<TransformComponent>(near).Anchored
                && !_containers.IsEntityInContainer(near))
                return near;
        }

        return null;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<TimeSpan>(StartedKey);
    }
}

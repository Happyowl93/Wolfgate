using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Wieldable.Components;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Puts the item in the mob's active hand, from the floor or its own storage.</summary>
public sealed partial class MobTakeItemOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private SharedHandsSystem _hands = default!;
    private MobInventorySystem _inventory = default!;
    private MobItemUseSystem _items = default!;
    private SharedInteractionSystem _interaction = default!;

    /// <summary>Blackboard key of the item to take.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>Seconds the mob waits for its hands to come free for an item that needs both.</summary>
    [DataField]
    public float HandsWait = 1f;

    /// <summary>Blackboard key of the time waited so far.</summary>
    [DataField]
    public string WaitKey = "TakeWait";

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<float>(WaitKey);
    }

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _hands = sysManager.GetEntitySystem<SharedHandsSystem>();
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
        _interaction = sysManager.GetEntitySystem<SharedInteractionSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager) || !_entManager.EntityExists(item))
            return HTNOperatorStatus.Failed;

        if (!_hands.IsHolding(owner, item, out var hand))
        {
            // Planned earlier: since then someone may have picked it up, or it may lie out of reach.
            var stored = _items.TryGetSupplyPoint(item, out var point);
            if (!_items.IsFree(owner, item)
                || !_items.IsCarried(owner, item) && !_interaction.InRangeUnobstructed(owner, stored ? point : item)
                || !_items.OpenFor(owner, item))
            {
                _items.Reject(owner, item);
                return HTNOperatorStatus.Failed;
            }

            // An item that needs both hands: the gun goes away first, and the hand it held frees a tick later.
            if (_entManager.TryGetComponent<MultiHandedItemComponent>(item, out var multi))
            {
                if (!_entManager.TryGetComponent<HandsComponent>(owner, out var hands)
                    || hands.Count < multi.HandsNeeded)
                {
                    _items.Reject(owner, item);
                    return HTNOperatorStatus.Failed;
                }

                // The item comes out of the bag first, so the gun can take its place there.
                if (stored || _items.IsCarried(owner, item))
                    _inventory.Unstow(item);

                if (!_inventory.PutGunAway(owner))
                {
                    _inventory.TakeGunBack(owner);
                    _items.Reject(owner, item);
                    return HTNOperatorStatus.Failed;
                }

                if (hands.CountFreeHands() < multi.HandsNeeded)
                {
                    var waited = blackboard.GetValueOrDefault<float>(WaitKey, _entManager) + frameTime;
                    blackboard.SetValue(WaitKey, waited);
                    if (waited < HandsWait)
                        return HTNOperatorStatus.Continuing;

                    _inventory.TakeGunBack(owner);
                    _items.Reject(owner, item);
                    return HTNOperatorStatus.Failed;
                }
            }

            _inventory.FreeHand(owner);
            var one = _items.TakeOneOf(owner, item);
            if (one != item)
            {
                item = one;
                blackboard.SetValue(Key, item);
            }
            else if (stored || _items.IsCarried(owner, item))
            {
                _inventory.Unstow(item);
            }

            if (!_hands.TryPickupAnyHand(owner, item) || !_hands.IsHolding(owner, item, out hand))
            {
                _items.Reject(owner, item);
                return HTNOperatorStatus.Failed;
            }
        }

        _hands.TrySetActiveHand(owner, hand.Name);
        _items.ClearSeek(owner, item);

        // A two-handed weapon taken from a bag or the floor is wielded, as the kit weapon is when the mob is armed.
        if (_entManager.HasComponent<WieldableComponent>(item))
            _inventory.Ready(owner, item);

        return _hands.GetActiveItem(owner) == item ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }
}

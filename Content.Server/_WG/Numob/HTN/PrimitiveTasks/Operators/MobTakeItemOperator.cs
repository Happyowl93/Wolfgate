using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Puts the item in the mob's active hand, from the floor or its own storage.</summary>
[NumobRequires]
public sealed partial class MobTakeItemOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private SharedHandsSystem _hands = default!;
    private MobInventorySystem _inventory = default!;
    private MobItemUseSystem _items = default!;
    private SharedInteractionSystem _interaction = default!;

    /// <summary>Blackboard key of the item to take.</summary>
    [DataField]
    public string Key = "Item";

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
            if (!_items.IsFree(owner, item)
                || !_items.IsCarried(owner, item) && !_interaction.InRangeUnobstructed(owner, item))
            {
                _items.Reject(owner, item);
                return HTNOperatorStatus.Failed;
            }

            _inventory.FreeHand(owner);
            if (_items.IsCarried(owner, item))
                _inventory.Unstow(item);

            if (!_hands.TryPickupAnyHand(owner, item) || !_hands.IsHolding(owner, item, out hand))
            {
                _items.Reject(owner, item);
                return HTNOperatorStatus.Failed;
            }
        }

        _hands.TrySetActiveHand(owner, hand.Name);
        return _hands.GetActiveItem(owner) == item ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }
}

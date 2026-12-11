using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Puts the item under <see cref="Key"/> in the mob's hand, from the floor or, with <see cref="Unstow"/>, its own
/// storage. One another mob has claimed since planning fails the task; one that can't be taken is rejected.
/// </summary>
[NumobRequires]
public sealed partial class MobTakeItemOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobErrandSystem _errands = default!;
    private SharedHandsSystem _hands = default!;
    private MobInventorySystem _inventory = default!;
    private MobItemUseSystem _items = default!;
    private SharedInteractionSystem _interaction = default!;

    /// <summary>Blackboard key of the item to take.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>How close, in tiles, the mob has to stand to an item it doesn't carry.</summary>
    [DataField]
    public float Reach = SharedInteractionSystem.InteractionRange;

    /// <summary>Frees a hand first and takes a carried item out of the mob's own bags.</summary>
    [DataField]
    public bool Unstow = true;

    /// <summary>Makes the item's hand the active one, and finishes only once it is.</summary>
    [DataField]
    public bool SetActive = true;

    /// <summary>
    /// Above zero, an item that can't be taken is left alone by every mob for this long. At zero only this mob skips
    /// it, for its <see cref="MobItemUseComponent.RejectTime"/>.
    /// </summary>
    [DataField]
    public TimeSpan RejectAll;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _errands = sysManager.GetEntitySystem<MobErrandSystem>();
        _hands = sysManager.GetEntitySystem<SharedHandsSystem>();
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
        _interaction = sysManager.GetEntitySystem<SharedInteractionSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager) || _entManager.Deleted(item))
            return HTNOperatorStatus.Failed;

        if (!_hands.IsHolding(owner, item, out var hand))
        {
            var carried = _items.IsCarried(owner, item);

            // Planned earlier: since then another mob may have claimed it or picked it up, or it may lie out of reach.
            if (!carried && !_errands.Free(owner, item))
                return HTNOperatorStatus.Failed;

            if (!_items.IsFree(owner, item) || !carried && !_interaction.InRangeUnobstructed(owner, item, Reach))
                return Reject(owner, item);

            if (Unstow)
            {
                _inventory.FreeHand(owner);
                if (carried)
                    _inventory.Unstow(item);
            }

            if (!_hands.TryPickupAnyHand(owner, item) || !_hands.IsHolding(owner, item, out hand))
                return Reject(owner, item);
        }

        if (!SetActive)
            return HTNOperatorStatus.Finished;

        _hands.TrySetActiveHand(owner, hand.Name);
        return _hands.GetActiveItem(owner) == item ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }

    private HTNOperatorStatus Reject(EntityUid owner, EntityUid item)
    {
        if (RejectAll > TimeSpan.Zero)
            _errands.Reject(item, RejectAll);
        else
            _items.Reject(owner, item);

        return HTNOperatorStatus.Failed;
    }
}

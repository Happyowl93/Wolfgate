using Content.Shared._WG.CharacterSize;
using Content.Shared.Clothing.Components;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared.Clothing.EntitySystems;

/// <summary>The target is the garment currently worn, and the used item is its replacement.</summary>
[Serializable, NetSerializable]
public sealed partial class WGQuickSwapEvent : SimpleDoAfterEvent
{
    /// <summary>Slot selected when the swap began.</summary>
    [DataField]
    public string Slot = string.Empty;
}

public abstract partial class ClothingSystem
{
    [Dependency] private SharedCharacterSizeSystem _sizes = default!;
    [Dependency] private SharedDoAfterSystem _swapDoAfter = default!;

    /// <summary>Keep the current outfit in its slot until the replacement frees a hand.</summary>
    private bool DelayQuickSwap(EntityUid user, Entity<ClothingComponent> suit, string slot,
        EntityUid previous, ClothingComponent? worn)
    {
        var delay = _sizes.SuitDelay(user, suit, suit.Comp.EquipDelay);
        if (delay <= TimeSpan.Zero || delay == suit.Comp.EquipDelay)
            return false;

        delay += worn?.UnequipDelay ?? TimeSpan.Zero;
        _swapDoAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, delay,
            new WGQuickSwapEvent { Slot = slot }, suit, previous, suit)
        {
            NeedHand = true,
            BreakOnMove = true,
        });
        return true;
    }

    private void OnQuickSwap(Entity<ClothingComponent> suit, ref WGQuickSwapEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } previous
            || !_handsSystem.IsHolding(args.User, suit.Owner)
            || !_invSystem.TryGetSlotEntity(args.User, args.Slot, out var current) || current != previous
            || !_invSystem.CanEquip(args.User, suit, args.Slot, out _)
            || !_invSystem.TryUnequip(args.User, args.Slot, silent: true))
            return;

        args.Handled = _invSystem.TryEquip(args.User, suit, args.Slot, silent: true, clothing: suit.Comp);
        if (args.Handled)
            _handsSystem.PickupOrDrop(args.User, previous);
        else
            _invSystem.TryEquip(args.User, previous, args.Slot, silent: true);
    }
}

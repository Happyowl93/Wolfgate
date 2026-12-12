using System.Diagnostics.CodeAnalysis;
using Content.Shared.Atmos.Components;
using Content.Shared.Explosion.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Server._WG.Numob;

/// <summary>Raised on a mob that just drew a weapon into its active hand (<see cref="MobInventorySystem.TryDraw"/>).</summary>
[ByRefEvent]
public readonly record struct MobWeaponDrawnEvent(EntityUid Weapon);

/// <summary>
/// Drawing from and holstering to equipment slots (<see cref="MobInventoryComponent.DrawSlots"/>): the best weapon in
/// a slot goes into the active hand in one container move and back into its slot afterwards. A weapon picked up is
/// drawn where it is held and holstered in the first free slot that takes it.
/// </summary>
public sealed partial class MobInventorySystem
{
    /// <summary>Whether the drawn weapon is still in hand.</summary>
    public bool IsDrawn(EntityUid uid)
    {
        return TryComp<MobInventoryComponent>(uid, out var comp) && IsDrawn(uid, comp);
    }

    private bool IsDrawn(EntityUid uid, MobInventoryComponent comp)
    {
        return comp.Drawn is { } drawn && !TerminatingOrDeleted(drawn) && _hands.IsHolding(uid, drawn, out _);
    }

    /// <summary>
    /// Puts the best weapon into the active hand: one in a draw slot, unless one already held scores as well. True
    /// when a weapon is in hand afterwards, including one already drawn. A mob with no draw slots only answers
    /// whether it holds a weapon.
    /// </summary>
    public bool TryDraw(EntityUid uid)
    {
        if (!TryComp<MobInventoryComponent>(uid, out var comp))
            return false;
        if (IsDrawn(uid, comp))
            return true;
        if (comp.DrawSlots.Count == 0)
            return FindHeldWeapon(uid, comp) != null;

        comp.Drawn = null;
        comp.HolsterSlot = null;

        var found = FindSlotWeapon(uid, comp, out var item, out var slot);
        // A weapon already in hand, such as one picked up, unless a slot holds a better one (a work tool swings too).
        if (FindHeldWeapon(uid, comp) is { } held
            && (!found || WeaponScore(comp, held, null) >= WeaponScore(comp, item!.Value, slot)))
        {
            _hands.TrySelect(uid, held);
            Wield(uid, held);
            comp.Drawn = held;
            RaiseDrawn(uid, held);
            return true;
        }

        if (!found || item == null || slot == null)
            return false;

        // Straight out of the slot into any free hand when the containers allow it; otherwise unequip first.
        if (!_hands.TryPickupAnyHand(uid, item.Value, checkActionBlocker: false, animateUser: false, animate: false))
        {
            if (!_inventory.TryUnequip(uid, slot, silent: true, force: true))
                return false;

            if (!_hands.TryPickupAnyHand(uid, item.Value, checkActionBlocker: false, animateUser: false, animate: false))
            {
                _inventory.TryEquip(uid, item.Value, slot, silent: true, force: true);
                return false;
            }
        }

        // Combat shoots with the active hand; a two-handed weapon fires with its wielded spread.
        _hands.TrySelect(uid, item.Value);
        Wield(uid, item.Value);
        comp.Drawn = item;
        comp.HolsterSlot = slot;
        RaiseDrawn(uid, item.Value);
        return true;
    }

    private void RaiseDrawn(EntityUid uid, EntityUid weapon)
    {
        var ev = new MobWeaponDrawnEvent(weapon);
        RaiseLocalEvent(uid, ref ev);
    }

    /// <summary>Puts the drawn weapon back into the slot it came from. Safe to call at any time.</summary>
    public void TryHolster(EntityUid uid)
    {
        if (!TryComp<MobInventoryComponent>(uid, out var comp) || comp.Drawn is not { } drawn)
            return;

        if (TerminatingOrDeleted(drawn) || !_hands.IsHolding(uid, drawn, out _))
        {
            comp.Drawn = null;
            comp.HolsterSlot = null;
            return;
        }

        Unwield(uid, drawn);
        if (comp.HolsterSlot is { } slot)
        {
            if (!_inventory.TryEquip(uid, drawn, slot, silent: true, force: true))
                return;
        }
        // A weapon picked up has no slot of its own: the first draw slot that takes it, else a bag, else the floor.
        else if (!EquipAnyDrawSlot(uid, comp, drawn) && !StowHeld(uid, drawn))
            return;

        comp.Drawn = null;
        comp.HolsterSlot = null;
    }

    /// <summary>
    /// Readies the drawn gun: racks it when it has rounds, or fills a bottomless one back up. True when it can fire.
    /// Empty with ammo to fetch, numob's reload takes over; dry, numob's stow holsters it and draws the next.
    /// </summary>
    public bool TryReady(EntityUid uid)
    {
        if (!TryComp<MobInventoryComponent>(uid, out var comp) || comp.Drawn is not { } gun
            || !IsDrawn(uid, comp) || !HasComp<GunComponent>(gun))
            return false;

        if (GetAmmo(gun) <= 0 && !RefillBottomless(uid, gun))
            return false;

        Ready(uid, gun);
        return GetAmmo(gun) > 0;
    }

    /// <summary>Whether the mob has a weapon in hand or one in a draw slot.</summary>
    public bool HasWeapon(EntityUid uid)
    {
        return TryComp<MobInventoryComponent>(uid, out var comp)
               && (IsDrawn(uid, comp) || FindHeldWeapon(uid, comp) != null || FindSlotWeapon(uid, comp, out _, out _));
    }

    /// <summary>Whether the mob has in hand, or would draw, a gun it can fire.</summary>
    public bool HasLoadedGun(EntityUid uid)
    {
        if (!TryComp<MobInventoryComponent>(uid, out var comp))
            return false;

        EntityUid? gun = null;
        if (IsDrawn(uid, comp))
            gun = comp.Drawn;
        else if (FindSlotWeapon(uid, comp, out var best, out _))
            gun = best;

        return gun is { } held && HasComp<GunComponent>(held) && (GetAmmo(held) > 0 || CarriesAmmo(uid, held));
    }

    /// <summary>Whether a draw slot holds a gun the mob can fire or feed.</summary>
    private bool HasSlotGun(EntityUid uid, MobInventoryComponent comp)
    {
        return FindSlotWeapon(uid, comp, out var item, out _) && HasComp<GunComponent>(item);
    }

    /// <summary>Whether the gun is the weapon the mob drew from a slot or in hand.</summary>
    private bool IsDrawnGun(EntityUid uid, EntityUid gun)
    {
        return TryComp<MobInventoryComponent>(uid, out var comp) && comp.Drawn == gun && IsDrawn(uid, comp);
    }

    /// <summary>Holsters a dry drawn gun and draws the next best weapon. False when it stays in hand.</summary>
    private bool HolsterDry(EntityUid uid, EntityUid gun)
    {
        TryHolster(uid);
        if (IsDrawnGun(uid, gun))
            return false;

        TryDraw(uid);
        return true;
    }

    private bool EquipAnyDrawSlot(EntityUid uid, MobInventoryComponent comp, EntityUid item)
    {
        foreach (var name in comp.DrawSlots)
        {
            if (!_inventory.TryGetSlotEntity(uid, name, out _) && _inventory.TryEquip(uid, item, name, silent: true))
                return true;
        }

        return false;
    }

    /// <summary>The best weapon already in the mob's hands, such as one it picked up.</summary>
    private EntityUid? FindHeldWeapon(EntityUid uid, MobInventoryComponent comp)
    {
        EntityUid? item = null;
        var best = 0;
        foreach (var held in _hands.EnumerateHeld(uid))
        {
            var score = WeaponScore(comp, held, null);
            if (score <= best)
                continue;

            best = score;
            item = held;
        }

        return item;
    }

    private bool FindSlotWeapon(EntityUid uid, MobInventoryComponent comp,
        [NotNullWhen(true)] out EntityUid? item, [NotNullWhen(true)] out string? slot)
    {
        item = null;
        slot = null;
        var best = 0;
        foreach (var name in comp.DrawSlots)
        {
            if (!_inventory.TryGetSlotEntity(uid, name, out var candidate))
                continue;

            var score = WeaponScore(comp, candidate.Value, name);
            if (score <= best)
                continue;

            best = score;
            item = candidate;
            slot = name;
        }

        return item != null;
    }

    /// <summary>
    /// A gun it can fire or feed in the first draw slot over any other gun, over anything that swings. Tanks and
    /// grenades are no weapons.
    /// </summary>
    private int WeaponScore(MobInventoryComponent comp, EntityUid item, string? slot)
    {
        if (HasComp<GasTankComponent>(item) || HasComp<OnUseTimerTriggerComponent>(item))
            return 0;
        if (HasComp<GunComponent>(item))
        {
            if (GetAmmo(item) <= 0 && !CarriesAmmo(Transform(item).ParentUid, item))
                return 0;

            return comp.DrawSlots.Count > 0 && slot == comp.DrawSlots[0] ? 3 : 2;
        }

        return HasComp<MeleeWeaponComponent>(item) ? 1 : 0;
    }
}

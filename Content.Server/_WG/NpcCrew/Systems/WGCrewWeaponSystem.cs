using System.Diagnostics.CodeAnalysis;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Explosion.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Draws a crewman's best weapon from its equipment slots into its active hand and holsters it again. Weapons live
/// in slots, never in bags, so a draw is one container move. Spare magazines may also ride in webbing worn in one. A
/// weapon he picked up (numob's item use) is drawn where it is held and holstered in the first slot that takes it.
/// </summary>
public sealed partial class WGCrewWeaponSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private MobInventorySystem _mobInventory = default!;

    /// <summary>Slots searched for a weapon, in the order ties are broken. Grenades are carried in the same slots.</summary>
    public static readonly string[] WeaponSlots = { "back", "suitstorage", "belt", "pocket1", "pocket2" };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewWeaponComponent, MobStowGunEvent>(OnStowGun);
    }

    /// <summary>A dry gun the crewman drew goes back to its slot, and the next best weapon comes out.</summary>
    private void OnStowGun(Entity<WGCrewWeaponComponent> ent, ref MobStowGunEvent args)
    {
        if (ent.Comp.Drawn != args.Gun || !IsDrawn(ent))
            return;

        if (!args.Execute)
        {
            args.Handled = true;
            return;
        }

        _mobInventory.Unwield(ent, args.Gun);
        TryHolster(ent);
        if (IsDrawn(ent))
            return;

        args.Handled = true;
        EntityManager.System<WGCrewSpeechSystem>().Say(ent, "empty");
        TryDraw(ent);
    }

    /// <summary>
    /// Readies the drawn gun: racks it when it has rounds, or fills a bottomless one back up. Empty with ammo to fetch,
    /// numob's reload takes over; dry, numob's stow puts it away (<see cref="OnStowGun"/>).
    /// </summary>
    public bool TryReady(EntityUid uid)
    {
        if (!TryComp<WGCrewWeaponComponent>(uid, out var weapon) || weapon.Drawn is not { } gun
            || !IsDrawn(uid) || !HasComp<GunComponent>(gun))
            return false;

        if (_mobInventory.GetAmmo(gun) <= 0 && !_mobInventory.RefillBottomless(uid, gun))
            return false;

        _mobInventory.Ready(uid, gun);
        return _mobInventory.GetAmmo(gun) > 0;
    }

    /// <summary>Whether the drawn weapon is still in hand.</summary>
    public bool IsDrawn(EntityUid uid)
    {
        return TryComp<WGCrewWeaponComponent>(uid, out var weapon)
               && weapon.Drawn is { } drawn
               && !TerminatingOrDeleted(drawn)
               && _hands.IsHolding(uid, drawn, out _);
    }

    /// <summary>
    /// Puts the best weapon in a slot into the active hand. True when a weapon is in hand afterwards, including one
    /// that was already drawn.
    /// </summary>
    public bool TryDraw(EntityUid uid)
    {
        if (IsDrawn(uid))
            return true;

        var weapon = EnsureComp<WGCrewWeaponComponent>(uid);
        weapon.Drawn = null;
        weapon.HolsterSlot = null;

        var found = FindBest(uid, out var item, out var slot);
        // A weapon already in hand, such as one he picked up, unless a slot holds a better one (a work tool swings too).
        if (FindHeld(uid) is { } held && (!found || Score(held, string.Empty) >= Score(item!.Value, slot!)))
        {
            _hands.TrySelect(uid, held);
            _mobInventory.Wield(uid, held);
            weapon.Drawn = held;
            EntityManager.System<WGCrewSpeechSystem>().Say(uid, "engage");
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

        // The combat compounds shoot with the active hand; a two-handed weapon fires with its wielded spread.
        _hands.TrySelect(uid, item.Value);
        _mobInventory.Wield(uid, item.Value);
        weapon.Drawn = item;
        weapon.HolsterSlot = slot;
        EntityManager.System<WGCrewSpeechSystem>().Say(uid, "engage");
        return true;
    }

    /// <summary>Whether the crewman has a weapon in hand or one in a slot to draw.</summary>
    public bool HasWeapon(EntityUid uid)
    {
        return IsDrawn(uid) || FindHeld(uid) != null || FindBest(uid, out _, out _);
    }

    /// <summary>Whether the crewman has in hand, or would draw, a gun he can fire.</summary>
    public bool HasLoadedGun(EntityUid uid)
    {
        EntityUid? gun = null;
        if (IsDrawn(uid))
            gun = Comp<WGCrewWeaponComponent>(uid).Drawn;
        else if (FindBest(uid, out var best, out _))
            gun = best;

        return gun is { } held && HasComp<GunComponent>(held) && (_mobInventory.GetAmmo(held) > 0 || _mobInventory.CarriesAmmo(uid, held));
    }

    /// <summary>Puts the drawn weapon back into the slot it came from. Safe to call at any time.</summary>
    public void TryHolster(EntityUid uid)
    {
        if (!TryComp<WGCrewWeaponComponent>(uid, out var weapon) || weapon.Drawn is not { } drawn)
            return;

        if (TerminatingOrDeleted(drawn) || !_hands.IsHolding(uid, drawn, out _))
        {
            weapon.Drawn = null;
            weapon.HolsterSlot = null;
            return;
        }

        if (weapon.HolsterSlot is { } slot)
        {
            if (!_inventory.TryEquip(uid, drawn, slot, silent: true, force: true))
                return;
        }
        // A weapon he picked up has no slot of its own: the first weapon slot that takes it, else a bag, else the floor.
        else if (!EquipAnySlot(uid, drawn) && !_mobInventory.StowHeld(uid, drawn))
            return;

        weapon.Drawn = null;
        weapon.HolsterSlot = null;
    }

    private bool EquipAnySlot(EntityUid uid, EntityUid item)
    {
        foreach (var name in WeaponSlots)
        {
            if (!_inventory.TryGetSlotEntity(uid, name, out _) && _inventory.TryEquip(uid, item, name, silent: true))
                return true;
        }

        return false;
    }

    /// <summary>The best weapon already in his hands, such as one he picked up.</summary>
    private EntityUid? FindHeld(EntityUid uid)
    {
        EntityUid? item = null;
        var best = 0;
        foreach (var held in _hands.EnumerateHeld(uid))
        {
            var score = Score(held, string.Empty);
            if (score <= best)
                continue;

            best = score;
            item = held;
        }

        return item;
    }

    private bool FindBest(EntityUid uid, [NotNullWhen(true)] out EntityUid? item, [NotNullWhen(true)] out string? slot)
    {
        item = null;
        slot = null;
        var best = 0;

        foreach (var name in WeaponSlots)
        {
            if (!_inventory.TryGetSlotEntity(uid, name, out var candidate))
                continue;

            var score = Score(candidate.Value, name);
            if (score <= best)
                continue;

            best = score;
            item = candidate;
            slot = name;
        }

        return item != null;
    }

    /// <summary>Longarms over sidearms over anything that swings; everything else, grenades included, is not a weapon.</summary>
    private int Score(EntityUid item, string slot)
    {
        if (HasComp<Content.Shared.Atmos.Components.GasTankComponent>(item) || HasComp<OnUseTimerTriggerComponent>(item))
            return 0;
        if (HasComp<GunComponent>(item))
            return _mobInventory.GetAmmo(item) > 0 || _mobInventory.CarriesAmmo(Transform(item).ParentUid, item) ? (slot == "back" ? 3 : 2) : 0;

        return HasComp<MeleeWeaponComponent>(item) ? 1 : 0;
    }
}

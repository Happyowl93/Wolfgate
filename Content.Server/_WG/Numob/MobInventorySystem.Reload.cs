using System.Linq;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Whitelist;
using Content.Shared.Wieldable.Components;

namespace Content.Server._WG.Numob;

public sealed partial class MobInventorySystem
{
    private void OnCartridgeCandidate(Entity<CartridgeAmmoComponent> ent, ref MobItemCandidateEvent args)
    {
        if (ent.Comp.Spent)
            args.Cancelled = true;
    }

    private void OnBallisticCandidate(Entity<BallisticAmmoProviderComponent> ent, ref MobItemCandidateEvent args)
    {
        var boxFor = args.Query.AmmoFor;

        // A gun with its own ammo, such as a pump shotgun, is judged by OnGunCandidate, and is never an ammo box.
        if (HasComp<GunComponent>(ent))
        {
            if (boxFor != null)
                args.Cancelled = true;

            return;
        }

        if (GetAmmo(ent) <= args.Query.MinRounds || boxFor != null && !(ent.Comp.MayTransfer && SharesTag(ent.Comp.Whitelist, boxFor)))
            args.Cancelled = true;
    }

    private static bool SharesTag(EntityWhitelist? a, EntityWhitelist b)
    {
        if (a?.Tags == null || b.Tags == null)
            return false;

        foreach (var tag in a.Tags)
        {
            if (b.Tags.Contains(tag))
                return true;
        }

        return false;
    }

    /// <summary>Finds ammo the gun takes, preferring a magazine above the early-reload share.</summary>
    public bool TryFindAmmo(EntityUid uid, EntityUid gun, out EntityUid item, bool remember = true)
    {
        item = default;
        if (!TryGetAmmoWhitelist(gun, out var whitelist, out var magazine) || !TryComp<MobItemUseComponent>(uid, out var use))
            return false;

        if (magazine
            && TryComp<MobInventoryComponent>(uid, out var comp)
            && comp.EarlyReload > 0f
            && _errands.MayRetry(uid, whitelist))
        {
            var count = new GetAmmoCountEvent();
            RaiseLocalEvent(gun, ref count);
            var fuller = new MobItemQuery(whitelist, MinRounds: (int) (count.Capacity * comp.EarlyReload));
            if (_items.TryFindItem((uid, use), fuller, out item, remember))
                return true;

            _errands.ClearRetry(uid, whitelist);
        }

        if (_items.TryFindItem((uid, use), whitelist, true, out item, remember))
            return true;

        // A bottomless mob's own gun is its ammo: the reload fills it back up.
        if (IsBottomless(uid, gun))
        {
            item = gun;
            return true;
        }

        return false;
    }

    /// <summary>Whether the mob carries ammo for the gun, worn or held, or never runs dry.</summary>
    public bool CarriesAmmo(EntityUid uid, EntityUid gun)
    {
        return TryGetAmmoWhitelist(gun, out var whitelist, out _) && _items.Carries(uid, whitelist) || IsBottomless(uid, gun);
    }

    /// <summary>Whether the mob never runs dry and the gun has a ballistic store to fill.</summary>
    public bool IsBottomless(EntityUid uid, EntityUid gun)
    {
        return CompOrNull<MobInventoryComponent>(uid)?.Bottomless == true && BottomlessHolder(gun) != null;
    }

    /// <summary>Fills a bottomless mob's empty gun back to capacity. False when nothing went in.</summary>
    public bool RefillBottomless(EntityUid uid, EntityUid gun)
    {
        if (!IsBottomless(uid, gun)
            || BottomlessHolder(gun) is not { } holder
            || !TryComp<BallisticAmmoProviderComponent>(holder, out var ammo))
            return false;

        // Spent shells still fill a pump gun's tube until they are racked out.
        ClearSpent(uid, gun);
        var missing = ammo.Capacity - ammo.Container.ContainedEntities.Count;
        if (missing <= 0)
            return false;

        _gun.SetBallisticUnspawned((holder, ammo), missing);
        return true;
    }

    /// <summary>What a bottomless refill tops up: the gun's own ballistic store, else the magazine in it.</summary>
    private EntityUid? BottomlessHolder(EntityUid gun)
    {
        if (HasComp<BallisticAmmoProviderComponent>(gun))
            return gun;

        return TryGetSlot(gun, MagazineSlot, out var slot) && slot.Item is { } magazine
            && HasComp<BallisticAmmoProviderComponent>(magazine) ? magazine : null;
    }

    /// <summary>True when the held gun isn't dry and is out of the active hand or can be wielded but isn't.</summary>
    public bool NeedsReady(EntityUid uid)
    {
        if (!TryGetHeldGun(uid, out var gun) || IsDry(uid))
            return false;

        return _hands.GetActiveItem(uid) != gun
            || TryComp<WieldableComponent>(gun, out var wieldable)
            && !wieldable.Wielded
            && _wield.CanWield(gun, wieldable, uid, true);
    }

    /// <summary>True for an early reload, or an empty gun with ammo found once cover or the wait allows it.</summary>
    public bool CanReload(EntityUid uid)
    {
        if (!TryGetHeldGun(uid, out var gun))
            return false;

        var comp = CompOrNull<MobInventoryComponent>(uid);
        if (!IsEmpty(gun))
        {
            if (comp != null)
                comp.EmptySince = TimeSpan.Zero;

            return ReloadsEarly(uid, gun) && PositionAllowsReload(uid);
        }

        if (NeedsAmmo(gun) && !TryFindAmmo(uid, gun, out _))
            return false;

        if (comp == null)
            return PositionAllowsReload(uid);

        var now = _timing.CurTime;
        if (comp.EmptySince == TimeSpan.Zero)
            comp.EmptySince = now;

        return (now - comp.EmptySince).TotalSeconds >= comp.ReloadAnyway || PositionAllowsReload(uid);
    }

    /// <summary>True when the mob is due an early reload but its position doesn't allow it.</summary>
    public bool NeedsCoverToReload(EntityUid uid)
    {
        return TryGetHeldGun(uid, out var gun) && !IsEmpty(gun) && ReloadsEarly(uid, gun) && !PositionAllowsReload(uid);
    }

    /// <summary>True when the gun is low but not empty, fuller ammo is found and no ally is reloading.</summary>
    public bool ReloadsEarly(EntityUid uid, EntityUid gun)
    {
        if (!TryComp<MobInventoryComponent>(uid, out var comp) || comp.EarlyReload <= 0f || TryGetContainerSlot(gun, out _))
            return false;

        var count = new GetAmmoCountEvent();
        RaiseLocalEvent(gun, ref count);
        var ammo = GetAmmo(gun);
        var share = _aim.IsBlocked(uid) ? MathF.Max(comp.EarlyReload, comp.BlockedReload) : comp.EarlyReload;
        if (ammo == 0 || ammo > count.Capacity * share)
            return false;

        var now = _timing.CurTime;
        if (!TryFindAmmo(uid, gun, out var item)
            || item == gun
            || !TakesLooseRounds(gun) && GetAmmo(item) <= MathF.Max(ammo, count.Capacity * comp.EarlyReload))
            return false;

        if (now >= comp.NextEarlyCheck)
        {
            comp.NextEarlyCheck = now + EarlyInterval;
            comp.EarlyClear = !_squad.AllyReloading(uid);
        }

        return comp.EarlyClear;
    }

    /// <summary>
    /// True when the held gun is out, doesn't recharge and no ammo or ammo box for it is found. With
    /// <paramref name="remember"/> false a failed search starts no cooldown, for readouts that must not change the AI.
    /// </summary>
    public bool IsDry(EntityUid uid, bool remember = true)
    {
        if (!TryGetHeldGun(uid, out var gun) || !NeedsAmmo(gun) || Recharges(gun))
            return false;

        // Carried ammo counts for a mob that can't go looking for more too.
        if (TryGetAmmoWhitelist(gun, out var whitelist, out _) && _items.Carries(uid, whitelist))
            return false;

        return !TryFindAmmo(uid, gun, out _, remember) && !TryFindRefill(uid, out _, out _, remember);
    }

    /// <summary>Finds an ammo box, carried or in sight, whose rounds fit the empty magazine in the held gun.</summary>
    public bool TryFindRefill(EntityUid uid, out EntityUid box, out EntityUid magazine, bool remember = true)
    {
        box = default;
        magazine = default;
        if (!TryGetHeldGun(uid, out var gun)
            || !TryGetSlot(gun, MagazineSlot, out var slot)
            || slot.Item is not { } loaded
            || !TryComp<BallisticAmmoProviderComponent>(loaded, out var ballistic)
            || ballistic.Whitelist == null
            || ballistic.Count >= ballistic.Capacity
            || !TryComp<MobItemUseComponent>(uid, out var use))
            return false;

        magazine = loaded;
        return _items.TryFindItem((uid, use), new MobItemQuery(_boxes, AmmoFor: ballistic.Whitelist), out box, remember);
    }

    /// <summary>True when no ammo fits the empty gun but an ammo box does and the position allows a reload.</summary>
    public bool CanRefill(EntityUid uid)
    {
        return TryGetHeldGun(uid, out var gun)
            && IsEmpty(gun)
            && !TryFindAmmo(uid, gun, out _)
            && TryFindRefill(uid, out _, out _)
            && PositionAllowsReload(uid);
    }

    /// <summary>Moves one round from a box in reach into the magazine. False when none moved.</summary>
    public bool RefillRound(Entity<MobInventoryComponent> ent, EntityUid box, EntityUid magazine)
    {
        if (!TryComp<BallisticAmmoProviderComponent>(magazine, out var ballistic)
            || ballistic.Count >= ballistic.Capacity
            || !Exists(box)
            || (_transform.GetWorldPosition(box) - _transform.GetWorldPosition(ent)).Length() > ent.Comp.Reach)
            return false;

        _taken.Clear();
        var coordinates = Transform(ent).Coordinates;
        RaiseLocalEvent(box, new TakeAmmoEvent(1, _taken, coordinates, ent));
        var taken = _taken.Count > 0 ? _taken[0].Entity : null;
        _taken.Clear();
        if (taken is not { } round)
            return false;

        var before = ballistic.Count;
        _interaction.InteractUsing(ent, round, magazine, coordinates, false, false);
        if (ballistic.Count > before)
            return true;

        _transform.SetCoordinates(round, coordinates);
        return false;
    }

    /// <summary>False only when the mob knows the threat's position, isn't rushed and isn't hidden from it.</summary>
    private bool PositionAllowsReload(EntityUid uid)
    {
        if (!TryComp<MobCoverComponent>(uid, out var cover)
            || _timing.CurTime < cover.NoCoverUntil
            || _senses.IsRushed(uid)
            || !_senses.TryGetThreatPosition(uid, out var threat))
            return true;

        return _cover.IsHidden(threat, _transform.GetMapCoordinates(uid), cover.Margin);
    }

    /// <summary>
    /// Picks up the ammo if in reach, loads the gun and stows any other magazine left in hand. False when no round
    /// went in; the ammo is then skipped for a while.
    /// </summary>
    public bool Load(Entity<MobInventoryComponent> ent, EntityUid gun, EntityUid item)
    {
        if (!_hands.IsHolding(ent.Owner, item))
        {
            // Only the mob's own ammo or loose ammo, never what someone else has picked up since it was planned.
            if (!_items.IsFree(ent, item)
                || (_transform.GetWorldPosition(item) - _transform.GetWorldPosition(ent)).Length() > ent.Comp.Reach)
                return false;

            FreeHand(ent);
            Unstow(item);
            if (!_hands.TryPickupAnyHand(ent, item, false, animate: false))
                return false;
        }

        ClearSpent(ent, gun);
        var before = GetAmmo(gun);
        _interaction.InteractUsing(ent, item, gun, Transform(gun).Coordinates, false, false);

        foreach (var held in _hands.EnumerateHeld(ent.Owner).ToArray())
        {
            if (held != gun && HasComp<BallisticAmmoProviderComponent>(held))
                StowHeld(ent.Owner, held);
        }

        if (GetAmmo(gun) > before)
            return true;

        _items.Reject(ent, item);
        return false;
    }
}

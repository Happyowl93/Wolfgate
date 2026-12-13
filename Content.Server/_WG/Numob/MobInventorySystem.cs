using Content.Server.Power.Components;
using Content.Shared.Clothing.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Whitelist;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using System.Diagnostics.CodeAnalysis;
using Content.Server.Spawners.Components;
using Content.Server.Storage.Components;
using Content.Shared.EntityTable;
using Content.Shared.Item;
using Content.Shared.Mobs;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Random;
using System.Linq;
using System.Numerics;
using Content.Shared.Throwing;

namespace Content.Server._WG.Numob;

/// <summary>Arms mobs from kits and loot on spawn and answers gun, ammo and reload checks.</summary>
public sealed partial class MobInventorySystem : EntitySystem
{
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private EntityTableSystem _tables = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobAimSystem _aim = default!;
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private ItemSlotsSystem _slots = default!;
    [Dependency] private MobCoverSystem _cover = default!;
    [Dependency] private MobItemUseSystem _items = default!;
    [Dependency] private MobOrderSystem _order = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedVerbSystem _verbs = default!;
    [Dependency] private SharedWieldableSystem _wield = default!;
    [Dependency] private ThrowingSystem _throwing = default!;

    private const string MagazineSlot = "gun_magazine";
    private const string ChamberSlot = "gun_chamber";
    private const float InhandRange = 0.6f;

    private readonly HashSet<string> _inhand = new();
    private readonly HashSet<Entity<ItemComponent>> _dropped = new();

    private static readonly EntityWhitelist GunWhitelist = new() { Components = new[] { "Gun" } };

    private readonly Dictionary<string, MobWeaponKitPrototype> _kits = new();
    private readonly Dictionary<string, MobWeaponKitPrototype> _mobKits = new();
    private readonly List<EntityUid> _pending = new();
    private readonly List<EntityUid> _bags = new();
    private readonly List<(string Slot, EntityUid Bundle, List<string> Rolled)> _loot = new();
    private readonly List<(EntProtoId Id, float Prob)> _listed = new();
    private readonly List<(EntProtoId Id, int Bag)> _rolled = new();

    private static readonly TimeSpan EarlyInterval = TimeSpan.FromSeconds(1);

    private int _minRounds;
    private EntityWhitelist? _boxFor;
    private readonly EntityWhitelist _boxes = new() { Components = new[] { "BallisticAmmoProvider" } };

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobInventoryComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<MobInventoryComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<CartridgeAmmoComponent, MobItemCandidateEvent>(OnCartridgeCandidate);
        SubscribeLocalEvent<BallisticAmmoProviderComponent, MobItemCandidateEvent>(OnBallisticCandidate);
        SubscribeLocalEvent<GunComponent, MobItemCandidateEvent>(OnGunCandidate);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);

        LoadKits();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<MobWeaponKitPrototype>())
            LoadKits();
    }

    /// <summary>Indexes kits by marker glove and mob prototype, skipping kits that name missing prototypes.</summary>
    private void LoadKits()
    {
        _kits.Clear();
        _mobKits.Clear();
        foreach (var kit in _proto.EnumeratePrototypes<MobWeaponKitPrototype>())
        {
            if (Missing(kit.Weapon) || Missing(kit.Offhand) || Missing(kit.Ammo) || Missing(kit.Sidearm))
            {
                Log.Error($"Mob weapon kit {kit.ID} names an entity prototype that does not exist.");
                continue;
            }

            if (kit.Glove is { } glove)
                _kits[glove] = kit;

            foreach (var mob in kit.Mobs)
            {
                _mobKits[mob] = kit;
            }
        }
    }

    private bool Missing(EntProtoId? id)
    {
        return id != null && !_proto.HasIndex(id.Value);
    }

    private void OnMapInit(Entity<MobInventoryComponent> ent, ref MapInitEvent args)
    {
        _pending.Add(ent);
    }

    private void OnCartridgeCandidate(Entity<CartridgeAmmoComponent> ent, ref MobItemCandidateEvent args)
    {
        if (ent.Comp.Spent)
            args.Cancelled = true;
    }

    private void OnBallisticCandidate(Entity<BallisticAmmoProviderComponent> ent, ref MobItemCandidateEvent args)
    {
        // A gun with its own ammo, such as a pump shotgun, is judged by OnGunCandidate, and is never an ammo box.
        if (HasComp<GunComponent>(ent))
        {
            if (_boxFor != null)
                args.Cancelled = true;

            return;
        }

        if (GetAmmo(ent) <= _minRounds || _boxFor != null
            && !(ent.Comp.MayTransfer && SharesTag(ent.Comp.Whitelist, _boxFor)))
            args.Cancelled = true;
    }

    private void OnGunCandidate(Entity<GunComponent> ent, ref MobItemCandidateEvent args)
    {
        if (!IsUsableGun(args.User, ent))
            args.Cancelled = true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_pending.Count == 0)
            return;

        foreach (var uid in _pending)
        {
            if (!TryComp<MobInventoryComponent>(uid, out var comp))
                continue;

            Equip((uid, comp));

            // Numob went off before the kit came: the mob keeps its items but gets its built-in gun back.
            if (!TryComp<NumobComponent>(uid, out var ai) || !ai.Live)
                RestoreBuiltIn((uid, comp));
        }

        _pending.Clear();
    }

    /// <summary>Gives a mob its gun, ammo, offhand, sidearm and bagged loot from its kit or loot bundles.</summary>
    private void Equip(Entity<MobInventoryComponent> ent)
    {
        EntityUid? glove = null;
        MobWeaponKitPrototype? kit = null;
        foreach (var slot in ent.Comp.MarkerSlots)
        {
            if (_inventory.TryGetSlotEntity(ent, slot, out var worn)
                && MetaData(worn.Value).EntityPrototype is { } wornProto
                && _kits.TryGetValue(wornProto.ID, out kit))
            {
                glove = worn;
                break;
            }
        }

        if (kit == null && MetaData(ent).EntityPrototype is { } own)
            _mobKits.TryGetValue(own.ID, out kit);

        var coordinates = Transform(ent).Coordinates;
        RollLoot(ent);

        EntityUid? weapon = null;
        EntProtoId? ammo = null;
        var spares = 0;
        if (TryPickLootGun(ent, out var lootGun, out var caseAmmo, out var rolledIn, out var rolledAt))
        {
            var gun = Spawn(lootGun, coordinates);
            if (TryGetLootAmmo(ent, gun, lootGun, caseAmmo, kit, out ammo, out spares))
            {
                weapon = gun;
                rolledIn?.RemoveAt(rolledAt);
            }
            else
            {
                Del(gun);
                if (kit?.Weapon != null)
                    rolledIn?.RemoveAt(rolledAt);
            }
        }

        if (weapon == null)
        {
            if (kit == null)
            {
                _loot.Clear();
                return;
            }

            if (kit.Weapon is { } weaponProto)
            {
                weapon = Spawn(weaponProto, coordinates);
                RemoveRolled(weaponProto);
            }

            ammo = kit.Ammo;
            spares = kit.Spares;
        }

        ent.Comp.Kit = kit?.ID;
        ent.Comp.Armed = true;
        var hands = EnsureComp<HandsComponent>(ent);
        if (hands.Count == 0)
        {
            _hands.AddHand(ent, "hand_right", HandLocation.Right, hands);
            _hands.AddHand(ent, "hand_left", HandLocation.Left, hands);
        }

        if (glove != null && kit is { KeepMarker: false })
            Del(glove);

        RemoveBuiltIn(ent);

        if (weapon != null)
        {
            ent.Comp.Gunner = HasComp<GunComponent>(weapon);
            if (ammo is { } loaded && TryGetSlot(weapon.Value, MagazineSlot, out var slot) && !slot.HasItem)
                _slots.TryInsert(weapon.Value, slot, Spawn(loaded, coordinates), null);

            else if (ammo is { } bolt && TryGetContainerSlot(weapon.Value, out var boltSlot) && !boltSlot.HasItem)
                _slots.TryInsert(weapon.Value, boltSlot, Spawn(bolt, coordinates), null);

            _hands.TryPickupAnyHand(ent, weapon.Value, false, animate: false, handsComp: hands);
        }

        if (kit?.Offhand is { } offhand)
        {
            RemoveRolled(offhand);
            _hands.TryPickupAnyHand(ent, Spawn(offhand, coordinates), false, animate: false, handsComp: hands);
        }

        StowLoot(ent, coordinates);

        if (ammo is { } spareProto)
        {
            for (var i = 0; i < spares; i++)
            {
                var spare = Spawn(spareProto, coordinates);
                if (i < ent.Comp.SpareSlots.Count
                    && _inventory.TryEquip(ent, spare, ent.Comp.SpareSlots[i], true, true))
                    continue;

                if (!TryStow(spare, _bags.Count - 1))
                    Del(spare);
            }
        }

        if (kit?.Sidearm is { } sidearmProto)
        {
            var sidearm = Spawn(sidearmProto, coordinates);
            if (!TryStow(sidearm, _bags.Count - 1))
                Del(sidearm);
        }

        foreach (var supply in ent.Comp.Supplies)
        {
            for (var i = 0; i < supply.Amount; i++)
            {
                if (!_random.Prob(supply.Chance))
                    continue;

                var item = Spawn(supply.Id, coordinates);
                if (!TryStow(item, 0))
                    Del(item);
            }
        }

        foreach (var supply in ent.Comp.ExtraSupplies)
        {
            for (var i = 0; i < supply.Amount; i++)
            {
                if (!_random.Prob(supply.Chance))
                    continue;

                var item = Spawn(supply.Id, coordinates);
                if (!TryStow(item, 0))
                    Del(item);
            }
        }

        CollectInhand(ent, coordinates);

        if (weapon == null)
            return;

        if (HasComp<WieldableComponent>(weapon))
        {
            foreach (var held in _hands.EnumerateHeld(ent.Owner).ToArray())
            {
                if (held != weapon
                    && _hands.TryDrop(ent.Owner, held, checkActionBlocker: false)
                    && !TryStow(held, _bags.Count - 1))
                    _hands.TryPickupAnyHand(ent, held, false, animate: false, handsComp: hands);
            }
        }

        Ready(ent, weapon.Value);
    }

    /// <summary>
    /// Stows the in-hand items of the mob's loadout that lie at its feet. A simple mob has no hands when its loadout
    /// is equipped, so the loadout leaves them on the floor.
    /// </summary>
    private void CollectInhand(Entity<MobInventoryComponent> ent, EntityCoordinates coordinates)
    {
        if (!TryComp<LoadoutComponent>(ent, out var loadout) || loadout.StartingGear == null)
            return;

        _inhand.Clear();
        foreach (var id in loadout.StartingGear)
        {
            if (!_proto.TryIndex(id, out var gear))
                continue;

            foreach (var item in gear.Inhand)
            {
                _inhand.Add(item);
            }
        }

        if (_inhand.Count == 0)
            return;

        _dropped.Clear();
        _lookup.GetEntitiesInRange(coordinates, InhandRange, _dropped, LookupFlags.Uncontained);
        foreach (var item in _dropped)
        {
            if (MetaData(item).EntityPrototype is { } proto && _inhand.Contains(proto.ID) && !TryStow(item, 0))
                _hands.TryPickupAnyHand(ent, item, false, animate: false);
        }
    }

    /// <summary>Removes the mob's built-in gun, which the held weapon replaces.</summary>
    public void RemoveBuiltIn(Entity<MobInventoryComponent> ent)
    {
        foreach (var name in ent.Comp.Remove)
        {
            if (_factory.TryGetRegistration(name, out var registration))
                RemComp(ent, registration.Type);
        }
    }

    /// <summary>Gives a kit mob its built-in gun back from its prototype and puts the kit gun away.</summary>
    public void RestoreBuiltIn(Entity<MobInventoryComponent> ent)
    {
        if (!ent.Comp.Armed || !ent.Comp.Gunner || MetaData(ent).EntityPrototype is not { } prototype)
            return;

        var registry = new ComponentRegistry();
        foreach (var name in ent.Comp.Remove)
        {
            if (prototype.Components.TryGetValue(name, out var entry))
                registry[name] = entry;
        }

        EntityManager.AddComponents(ent, registry, false);

        foreach (var held in _hands.EnumerateHeld(ent.Owner).ToArray())
        {
            if (!HasComp<GunComponent>(held))
                continue;

            if (TryComp<WieldableComponent>(held, out var wieldable) && wieldable.Wielded)
                _wield.TryUnwield(held, wieldable, ent, true);

            if (!TryFindStow(ent, held, out var bag)
                || !_hands.TryDrop(ent.Owner, held, checkActionBlocker: false)
                || !_storage.Insert(bag, held, out _, playSound: false))
                _hands.TryPickupAnyHand(ent, held, false, animate: false);
        }
    }

    /// <summary>Takes the built-in gun off again and draws the kit gun from the bag, hand or floor.</summary>
    public void Rearm(Entity<MobInventoryComponent> ent)
    {
        if (!ent.Comp.Armed || !ent.Comp.Gunner)
            return;

        RemoveBuiltIn(ent);
        if (!TryGetHeldGun(ent, out var gun))
        {
            if (!TryComp<MobItemUseComponent>(ent, out var use)
                || !_items.TryFindItem((ent, use), GunWhitelist, false, out gun))
                return;

            Unstow(gun);
            if (!_hands.TryPickupAnyHand(ent, gun, false, animate: false))
                return;
        }

        Ready(ent, gun);
    }

    /// <summary>
    /// True when the mob has no gun it can feed, and holds no melee weapon or has a gun active. Never while its gun
    /// is put away for an item that needs both hands.
    /// </summary>
    public bool IsUnarmed(EntityUid uid)
    {
        if (!TryComp<MobInventoryComponent>(uid, out var comp)
            || _timing.CurTime < comp.GunAwayUntil
            || !TryComp<HandsComponent>(uid, out var hands)
            || hands.Count == 0)
            return false;

        if (TryGetHeldGun(uid, out _) && !IsDry(uid))
            return false;

        var melee = false;
        foreach (var held in _hands.EnumerateHeld(uid))
        {
            melee |= !HasComp<GunComponent>(held) && HasComp<MeleeWeaponComponent>(held);
        }

        return !melee || _hands.GetActiveItem(uid) is { } active && HasComp<GunComponent>(active);
    }

    /// <summary>
    /// True for a mob that came with a gun and has none in hand that it can fire. Never while its gun is put away
    /// for an item that needs both hands.
    /// </summary>
    public bool LostGun(EntityUid uid)
    {
        return TryComp<MobInventoryComponent>(uid, out var comp)
            && comp.Gunner
            && _timing.CurTime >= comp.GunAwayUntil
            && (!TryGetHeldGun(uid, out _) || IsDry(uid));
    }

    /// <summary>True when the gun has rounds or the mob carries ammo for it.</summary>
    private bool IsUsableGun(EntityUid uid, EntityUid gun)
    {
        return GetAmmo(gun) > 0
            || TryGetAmmoWhitelist(gun, out var whitelist, out _)
            && TryComp<MobItemUseComponent>(uid, out var use)
            && _items.Carries((uid, use), whitelist);
    }

    /// <summary>Finds a worn bag that takes the item.</summary>
    private bool TryFindStow(EntityUid uid, EntityUid item, out EntityUid bag)
    {
        bag = default;
        if (!_inventory.TryGetContainerSlotEnumerator(uid, out var slots))
            return false;

        while (slots.MoveNext(out var slot))
        {
            foreach (var worn in slot.ContainedEntities)
            {
                if (!TryComp<StorageComponent>(worn, out var storage)
                    || !_storage.CanInsert(worn, item, out _, storage))
                    continue;

                bag = worn;
                return true;
            }
        }

        return false;
    }

    /// <summary>True when the held gun is dry and a worn bag takes it.</summary>
    public bool CanStowGun(EntityUid uid)
    {
        return HasComp<MobInventoryComponent>(uid) && TryGetHeldGun(uid, out var gun) && IsDry(uid)
            && TryFindStow(uid, gun, out _);
    }

    /// <summary>Puts the held gun into a worn bag. It stays in hand when no bag takes it.</summary>
    public bool StowGun(EntityUid uid)
    {
        if (!TryGetHeldGun(uid, out var gun) || !TryFindStow(uid, gun, out var bag))
            return false;

        if (TryComp<WieldableComponent>(gun, out var wieldable) && wieldable.Wielded)
            _wield.TryUnwield(gun, wieldable, uid, true);

        if (!_hands.TryDrop(uid, gun, checkActionBlocker: false))
            return false;

        if (_storage.Insert(bag, gun, out _, playSound: false))
        {
            if (TryComp<MobInventoryComponent>(uid, out var comp))
                comp.StowedGun = gun;

            return true;
        }

        _hands.TryPickupAnyHand(uid, gun, false, animate: false);
        return false;
    }

    /// <summary>Takes the gun the mob put away back into a hand. True when it holds a gun afterwards.</summary>
    public bool DrawStowed(EntityUid uid)
    {
        if (TryGetHeldGun(uid, out _))
            return true;

        if (!TryGetStowedGun(uid, out var gun))
            return false;

        FreeHand(uid);
        Unstow(gun);
        if (!_hands.TryPickupAnyHand(uid, gun, false, animate: false))
            return false;

        Comp<MobInventoryComponent>(uid).StowedGun = null;
        return true;
    }

    private bool TryGetStowedGun(EntityUid uid, out EntityUid gun)
    {
        gun = default;
        if (!TryComp<MobInventoryComponent>(uid, out var comp)
            || comp.StowedGun is not { } stowed
            || !Exists(stowed)
            || !_items.IsCarried(uid, stowed)
                && !(_items.IsFree(uid, stowed) && _interaction.InRangeUnobstructed(uid, stowed)))
            return false;

        gun = stowed;
        return true;
    }

    /// <summary>
    /// Frees both hands for an item that needs them. Other held items go into a worn bag, else onto the floor. The
    /// gun goes into a worn bag, else is set down at the mob's feet. <see cref="TakeGunBack"/> takes the gun back.
    /// </summary>
    public bool PutGunAway(EntityUid uid)
    {
        if (!TryComp<MobInventoryComponent>(uid, out var comp))
            return true;

        comp.GunAwayUntil = _timing.CurTime + comp.GunAwayTime;
        foreach (var held in _hands.EnumerateHeld(uid).ToArray())
        {
            if (!HasComp<GunComponent>(held) && !HasComp<VirtualItemComponent>(held) && !StowHeld(uid, held))
                _hands.TryDrop(uid, held, checkActionBlocker: false);
        }

        if (!TryGetHeldGun(uid, out var gun))
            return true;

        if (!StowGun(uid))
        {
            if (TryComp<WieldableComponent>(gun, out var wieldable) && wieldable.Wielded)
                _wield.TryUnwield(gun, wieldable, uid, true);

            if (!_hands.TryDrop(uid, gun, checkActionBlocker: false))
                return false;

            comp.StowedGun = gun;
        }

        comp.AwayGun = gun;
        return true;
    }

    /// <summary>
    /// Ends the wait <see cref="PutGunAway"/> started and takes back the gun it put away. A gun the mob stowed for
    /// another reason, such as a dry one, stays where it is.
    /// </summary>
    public void TakeGunBack(EntityUid uid)
    {
        if (!TryComp<MobInventoryComponent>(uid, out var comp) || comp.GunAwayUntil == TimeSpan.Zero)
            return;

        comp.GunAwayUntil = TimeSpan.Zero;
        var away = comp.AwayGun;
        comp.AwayGun = null;
        if (away != null && comp.StowedGun == away && DrawStowed(uid) && TryGetHeldGun(uid, out var gun))
            Ready(uid, gun);
    }

    /// <summary>Rolls the mob's loot bundles and notes every entry they list, spawning nothing yet.</summary>
    private void RollLoot(Entity<MobInventoryComponent> ent)
    {
        _loot.Clear();
        _listed.Clear();

        foreach (var slot in ent.Comp.LootSlots)
        {
            if (!_inventory.TryGetSlotEntity(ent, slot, out var bundle)
                || !TryComp<SpawnItemsOnUseComponent>(bundle, out var spawn))
                continue;

            _loot.Add((slot, bundle.Value, EntitySpawnCollection.GetSpawns(spawn.Items, _random)));
            foreach (var entry in spawn.Items)
            {
                if (entry.PrototypeId is { } id)
                    _listed.Add((id, entry.SpawnProbability));
            }
        }
    }

    /// <summary>The gun the mob's loot gives it: the first one rolled, else the likeliest one listed.</summary>
    private bool TryPickLootGun(
        Entity<MobInventoryComponent> ent,
        out EntProtoId gun,
        out EntProtoId? caseAmmo,
        out List<string>? rolledIn,
        out int rolledAt)
    {
        foreach (var (_, _, rolled) in _loot)
        {
            for (var i = 0; i < rolled.Count; i++)
            {
                if (!TryGetGun(rolled[i], out gun, out caseAmmo) || ent.Comp.SkipGuns.Contains(gun))
                    continue;

                rolledIn = rolled;
                rolledAt = i;
                return true;
            }
        }

        rolledIn = null;
        rolledAt = 0;
        gun = default;
        caseAmmo = null;
        var best = 0f;
        foreach (var (id, prob) in _listed)
        {
            if (prob <= best || !TryGetGun(id, out var listed, out var listedAmmo)
                || ent.Comp.SkipGuns.Contains(listed))
                continue;

            best = prob;
            gun = listed;
            caseAmmo = listedAmmo;
        }

        return best > 0f;
    }

    /// <summary>Reads a loot entry as a gun. A weapon case counts as its gun, with the case's magazine.</summary>
    private bool TryGetGun(string id, out EntProtoId gun, out EntProtoId? caseAmmo)
    {
        gun = default;
        caseAmmo = null;
        if (!_proto.TryIndex<EntityPrototype>(id, out var proto))
            return false;

        if (proto.TryGetComponent<GunComponent>(out _, _factory))
        {
            gun = id;
            return true;
        }

        if (!proto.TryGetComponent<StorageFillComponent>(out var fill, _factory))
            return false;

        var found = false;
        foreach (var entry in fill.Contents)
        {
            if (entry.PrototypeId is not { } inside || !_proto.TryIndex<EntityPrototype>(inside, out var insideProto))
                continue;

            if (insideProto.TryGetComponent<GunComponent>(out _, _factory))
            {
                gun = inside;
                found = true;
            }
            else
            {
                caseAmmo ??= inside;
            }
        }

        return found;
    }

    /// <summary>What a loot gun reloads from. False when the mob cannot keep that gun fed.</summary>
    private bool TryGetLootAmmo(
        Entity<MobInventoryComponent> ent,
        EntityUid gun,
        EntProtoId gunProto,
        EntProtoId? caseAmmo,
        MobWeaponKitPrototype? kit,
        out EntProtoId? ammo,
        out int spares)
    {
        ammo = null;
        spares = 0;
        if (kit != null && kit.Weapon == gunProto)
        {
            ammo = kit.Ammo;
            spares = kit.Spares;
            return true;
        }

        if (TryGetSlot(gun, MagazineSlot, out var slot))
        {
            if (caseAmmo != null)
                ammo = caseAmmo;
            else if (slot.Item is { } magazine && GetAmmo(magazine) > 0
                && MetaData(magazine).EntityPrototype is { } magProto)
                ammo = magProto.ID;

            spares = ent.Comp.MagazineSpares;
            return ammo != null;
        }

        if (TryGetContainerSlot(gun, out var container))
        {
            ammo = container.StartingItem ?? kit?.Ammo;
            spares = ent.Comp.RoundSpares;
            return ammo != null;
        }

        if (TryComp<RevolverAmmoProviderComponent>(gun, out var revolver))
        {
            if (kit is { Ammo: { } loader, Weapon: { } kitWeapon }
                && _proto.Index<EntityPrototype>(kitWeapon)
                    .TryGetComponent<RevolverAmmoProviderComponent>(out var kitRevolver, _factory)
                && kitRevolver.FillPrototype == revolver.FillPrototype)
            {
                ammo = loader;
                spares = kit.Spares;
                return true;
            }

            ammo = revolver.FillPrototype;
            spares = ent.Comp.RoundSpares;
            return ammo != null;
        }

        if (TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic))
        {
            if (ballistic.Proto is not { } round)
                return false;

            ammo = round;
            spares = ent.Comp.RoundSpares;
        }

        return true;
    }

    /// <summary>Removes one rolled copy of the entry from the loot.</summary>
    private void RemoveRolled(string id)
    {
        foreach (var (_, _, rolled) in _loot)
        {
            if (rolled.Remove(id))
                return;
        }
    }

    /// <summary>Puts the rolled loot into real bags in place of the loot bundles.</summary>
    private void StowLoot(Entity<MobInventoryComponent> ent, EntityCoordinates coordinates)
    {
        _bags.Clear();
        _rolled.Clear();

        foreach (var (slot, bundle, rolled) in _loot)
        {
            Del(bundle);

            var index = 0;
            if (ent.Comp.Bags.TryGetValue(slot, out var bagProto))
            {
                var bag = Spawn(bagProto, coordinates);
                if (_inventory.TryEquip(ent, bag, slot, true, true))
                {
                    index = _bags.Count;
                    _bags.Add(bag);
                }
                else
                {
                    Del(bag);
                }
            }

            foreach (var id in rolled)
            {
                AddRolled(id, index);
            }
        }

        _loot.Clear();

        foreach (var (slot, bagProto) in ent.Comp.Bags)
        {
            if (_inventory.TryGetSlotEntity(ent, slot, out _))
                continue;

            var bag = Spawn(bagProto, coordinates);
            if (_inventory.TryEquip(ent, bag, slot, true, true))
                _bags.Add(bag);
            else
                Del(bag);
        }

        foreach (var slot in ent.Comp.StowSlots)
        {
            if (_inventory.TryGetSlotEntity(ent, slot, out var worn)
                && HasComp<StorageComponent>(worn)
                && !_bags.Contains(worn.Value))
                _bags.Add(worn.Value);
        }

        foreach (var (id, bag) in _rolled)
        {
            if (!_proto.Index<EntityPrototype>(id).TryGetComponent<ItemComponent>(out _, _factory))
            {
                ent.Comp.Overflow.Add(id);
                continue;
            }

            var item = Spawn(id, coordinates);
            if (TryStow(item, bag))
                continue;

            Del(item);
            ent.Comp.Overflow.Add(id);
        }
    }

    /// <summary>Queues a rolled loot entry for a bag, rolling an entity table spawner into its contents.</summary>
    private void AddRolled(string id, int bag)
    {
        if (!_proto.TryIndex<EntityPrototype>(id, out var proto))
            return;

        if (!proto.TryGetComponent<EntityTableSpawnerComponent>(out var table, _factory))
        {
            _rolled.Add((id, bag));
            return;
        }

        foreach (var sub in _tables.GetSpawns(table.Table))
        {
            _rolled.Add((sub, bag));
        }
    }

    /// <summary>Puts the item into the first bag that takes it, starting at the given index.</summary>
    private bool TryStow(EntityUid item, int first)
    {
        for (var i = 0; i < _bags.Count; i++)
        {
            if (_storage.Insert(_bags[(first + i) % _bags.Count], item, out _, playSound: false))
                return true;
        }

        return false;
    }

    private void OnMobStateChanged(Entity<MobInventoryComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.OldMobState != MobState.Alive || ent.Comp.Overflow.Count == 0)
            return;

        var coordinates = Transform(ent).Coordinates;
        foreach (var id in ent.Comp.Overflow)
        {
            Spawn(id, coordinates);
        }

        ent.Comp.Overflow.Clear();
    }

    /// <summary>Finds the gun in the active hand, else any held gun.</summary>
    public bool TryGetHeldGun(EntityUid uid, out EntityUid gun)
    {
        gun = default;
        if (!TryComp<HandsComponent>(uid, out var hands))
            return false;

        if (_hands.GetActiveItem((uid, hands)) is { } active && HasComp<GunComponent>(active))
        {
            gun = active;
            return true;
        }

        foreach (var held in _hands.EnumerateHeld(uid))
        {
            if (!HasComp<GunComponent>(held))
                continue;

            gun = held;
            return true;
        }

        return false;
    }

    /// <summary>Counts the unspent rounds in a gun or magazine.</summary>
    public int GetAmmo(EntityUid uid)
    {
        if (TryComp<RevolverAmmoProviderComponent>(uid, out var revolver))
        {
            var unspent = 0;
            for (var i = 0; i < revolver.Capacity; i++)
            {
                if (revolver.Chambers[i] == true
                    || TryComp<CartridgeAmmoComponent>(revolver.AmmoSlots[i], out var cartridge) && !cartridge.Spent)
                    unspent++;
            }

            return unspent;
        }

        var ammo = new GetAmmoCountEvent();
        RaiseLocalEvent(uid, ref ammo);
        return ammo.Count - SpentShells(uid);
    }

    /// <summary>Spent shells a pump gun keeps until it is racked.</summary>
    private int SpentShells(EntityUid gun)
    {
        if (!TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic) || ballistic.AutoCycle)
            return 0;

        var spent = 0;
        foreach (var shell in ballistic.Entities)
        {
            if (TryComp<CartridgeAmmoComponent>(shell, out var cartridge) && cartridge.Spent)
                spent++;
        }

        return spent;
    }

    /// <summary>True when the shell a pump gun fires next is spent.</summary>
    private bool PumpNeedsRack(EntityUid gun)
    {
        if (!TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic)
            || ballistic.AutoCycle
            || !ballistic.Cycleable
            || ballistic.Entities.Count == 0)
            return false;

        var next = ballistic.Entities[ballistic.FireInLoadOrder ? 0 : ballistic.Entities.Count - 1];
        return TryComp<CartridgeAmmoComponent>(next, out var cartridge) && cartridge.Spent;
    }

    /// <summary>Racks a pump gun through its cycle verb, since using it in hand wields or unwields it.</summary>
    private void RackPump(EntityUid uid, EntityUid gun)
    {
        var text = Loc.GetString("gun-ballistic-cycle");
        foreach (var verb in _verbs.GetLocalVerbs(gun, uid, typeof(Verb)))
        {
            if (verb.Text != text)
                continue;

            _verbs.ExecuteVerb(verb, uid, gun);
            return;
        }
    }

    /// <summary>
    /// True when the gun is at capacity, or its single slot holds an item. A pump gun's spent shells take room
    /// until it is racked.
    /// </summary>
    public bool IsFull(EntityUid gun)
    {
        var ammo = new GetAmmoCountEvent();
        RaiseLocalEvent(gun, ref ammo);
        return TryGetContainerSlot(gun, out var slot) ? slot.HasItem : GetAmmo(gun) + SpentShells(gun) >= ammo.Capacity;
    }

    /// <summary>
    /// Makes room for fresh rounds: racks spent shells out of a pump gun and empties a revolver with spent
    /// casings, whose chambers take nothing until they are cleared. Emptying throws out every round, so a
    /// revolver with live rounds left is not emptied.
    /// </summary>
    public void ClearSpent(EntityUid uid, EntityUid gun)
    {
        if (TryComp<RevolverAmmoProviderComponent>(gun, out var revolver))
        {
            if (HasSpentCasing(revolver) && GetAmmo(gun) == 0)
                _gun.EmptyRevolver(gun, revolver, uid);

            return;
        }

        if (!TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic))
            return;

        // Each rack ejects one shell; bounded in case the cycle verb is missing.
        for (var i = 0; i < ballistic.Capacity && PumpNeedsRack(gun); i++)
        {
            RackPump(uid, gun);
        }
    }

    /// <summary>
    /// False for a revolver that holds live rounds beside spent casings: it takes nothing until it is fired dry.
    /// </summary>
    private bool TakesRounds(EntityUid gun)
    {
        return !TryComp<RevolverAmmoProviderComponent>(gun, out var revolver)
            || !HasSpentCasing(revolver)
            || GetAmmo(gun) == 0;
    }

    private bool HasSpentCasing(RevolverAmmoProviderComponent revolver)
    {
        for (var i = 0; i < revolver.Capacity; i++)
        {
            if (revolver.Chambers[i] == false
                || TryComp<CartridgeAmmoComponent>(revolver.AmmoSlots[i], out var cartridge) && cartridge.Spent)
                return true;
        }

        return false;
    }

    /// <summary>The single slot of a gun that fires what is put straight into it, such as a crossbow.</summary>
    private bool TryGetContainerSlot(EntityUid gun, [NotNullWhen(true)] out ItemSlot? slot)
    {
        slot = null;
        return TryComp<ContainerAmmoProviderComponent>(gun, out var provider)
            && TryGetSlot(gun, provider.Container, out slot);
    }

    private bool Recharges(EntityUid gun)
    {
        return HasComp<RechargeBasicEntityAmmoComponent>(gun) || HasComp<BatterySelfRechargerComponent>(gun);
    }

    /// <summary>True when the gun has no rounds or needs racking before it fires.</summary>
    public bool IsEmpty(EntityUid gun)
    {
        return GetAmmo(gun) == 0 || NeedsRack(gun);
    }

    /// <summary>True when the gun's bolt is open, its chamber is empty or a pump gun holds a spent shell.</summary>
    private bool NeedsRack(EntityUid gun)
    {
        return PumpNeedsRack(gun)
            || TryComp<ChamberMagazineAmmoProviderComponent>(gun, out var chamber)
            && (chamber.BoltClosed == false || TryGetSlot(gun, ChamberSlot, out var slot) && !slot.HasItem);
    }

    private bool TryGetSlot(EntityUid uid, string id, [NotNullWhen(true)] out ItemSlot? slot)
    {
        slot = null;
        return TryComp<ItemSlotsComponent>(uid, out var slots) && _slots.TryGetSlot(uid, id, out slot, slots);
    }

    /// <summary>True when the gun has no rounds left.</summary>
    public bool NeedsAmmo(EntityUid gun)
    {
        return GetAmmo(gun) == 0;
    }

    /// <summary>True for a gun with no magazine slot.</summary>
    public bool TakesLooseRounds(EntityUid gun)
    {
        return !TryGetSlot(gun, MagazineSlot, out _);
    }

    /// <summary>The whitelist of ammo the gun takes, and whether that ammo is a magazine.</summary>
    private bool TryGetAmmoWhitelist(EntityUid gun, [NotNullWhen(true)] out EntityWhitelist? whitelist,
        out bool magazine)
    {
        whitelist = null;
        magazine = TryGetSlot(gun, MagazineSlot, out var slot);
        if (magazine)
            whitelist = slot!.Whitelist;
        else if (TryComp<BallisticAmmoProviderComponent>(gun, out var ballistic))
            whitelist = ballistic.Whitelist;
        else if (TryComp<RevolverAmmoProviderComponent>(gun, out var revolver))
            whitelist = revolver.Whitelist;
        else if (TryGetContainerSlot(gun, out var container))
            whitelist = container.Whitelist;

        return whitelist != null;
    }

    /// <summary>Finds ammo the gun takes, preferring a magazine above the early-reload share.</summary>
    public bool TryFindAmmo(EntityUid uid, EntityUid gun, out EntityUid item, bool remember = true)
    {
        item = default;
        if (!TryGetAmmoWhitelist(gun, out var whitelist, out var magazine)
            || !TryComp<MobItemUseComponent>(uid, out var use))
            return false;

        if (magazine
            && TryComp<MobInventoryComponent>(uid, out var comp)
            && comp.EarlyReload > 0f
            && !(use.FailedSearches.TryGetValue(whitelist, out var until) && _timing.CurTime < until))
        {
            var count = new GetAmmoCountEvent();
            RaiseLocalEvent(gun, ref count);
            _minRounds = (int) (count.Capacity * comp.EarlyReload);
            bool found;
            try
            {
                found = _items.TryFindItem((uid, use), whitelist, true, out item, remember);
            }
            finally
            {
                _minRounds = 0;
            }

            if (found)
                return true;

            use.FailedSearches.Remove(whitelist);
        }

        return _items.TryFindItem((uid, use), whitelist, true, out item, remember);
    }

    /// <summary>True when the held gun isn't dry and is out of the active hand or can be wielded but isn't.</summary>
    public bool NeedsReady(EntityUid uid)
    {
        // A refill keeps the ammo box in the active hand until it ends.
        if (!TryGetHeldGun(uid, out var gun) || IsDry(uid)
            || CompOrNull<MobInventoryComponent>(uid)?.RefillTarget != null)
            return false;

        return _hands.GetActiveItem(uid) != gun
            || TryComp<WieldableComponent>(gun, out var wieldable) && !wieldable.Wielded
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
        if (!TryComp<MobInventoryComponent>(uid, out var comp)
            || comp.EarlyReload <= 0f
            || TryGetContainerSlot(gun, out _)
            || !TakesRounds(gun))
            return false;

        var count = new GetAmmoCountEvent();
        RaiseLocalEvent(gun, ref count);
        var ammo = GetAmmo(gun);
        var share = _aim.IsBlocked(uid) ? MathF.Max(comp.EarlyReload, comp.BlockedReload) : comp.EarlyReload;
        if (ammo == 0 || ammo > count.Capacity * share)
            return false;

        var now = _timing.CurTime;
        if (!TryFindAmmo(uid, gun, out var item)
            || !TakesLooseRounds(gun) && GetAmmo(item) <= MathF.Max(ammo, count.Capacity * comp.EarlyReload))
            return false;

        if (now >= comp.NextEarlyCheck)
        {
            comp.NextEarlyCheck = now + EarlyInterval;
            comp.EarlyClear = !_order.AllyReloading(uid);
        }

        return comp.EarlyClear;
    }

    /// <summary>
    /// True when the held gun is out, doesn't recharge and no ammo or ammo box for it is found. With
    /// <paramref name="remember"/> false a failed search starts no cooldown, for readouts that must not change the mob.
    /// </summary>
    public bool IsDry(EntityUid uid, bool remember = true)
    {
        if (!TryGetHeldGun(uid, out var gun) || !NeedsAmmo(gun) || Recharges(gun))
            return false;

        if (TryComp<MobItemUseComponent>(uid, out var use)
            && TryGetAmmoWhitelist(gun, out var whitelist, out _)
            && _items.Carries((uid, use), whitelist))
            return false;

        return !TryFindAmmo(uid, gun, out _, remember) && !TryFindRefill(uid, out _, out _, remember);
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

    /// <summary>
    /// Finds an ammo box, carried or in sight, whose rounds fit what the mob's gun needs filled: the magazine in it,
    /// the gun itself when it takes loose rounds, or with no fight on a carried magazine.
    /// </summary>
    public bool TryFindRefill(EntityUid uid, out EntityUid box, out EntityUid target, bool remember = true)
    {
        box = default;
        target = default;
        if (!TryGetHeldGun(uid, out var gun) && !(IsCalm(uid) && TryGetStowedGun(uid, out gun))
            || !TryComp<MobItemUseComponent>(uid, out var use)
            || !TryGetFillTarget((uid, use), gun, out target, out var rounds))
            return false;

        _boxFor = rounds;
        try
        {
            return _items.TryFindItem((uid, use), _boxes, true, out box, remember);
        }
        finally
        {
            _boxFor = null;
        }
    }

    /// <summary>What loose rounds go into for this gun, and the whitelist of those rounds.</summary>
    private bool TryGetFillTarget(
        Entity<MobItemUseComponent> ent,
        EntityUid gun,
        out EntityUid target,
        [NotNullWhen(true)] out EntityWhitelist? rounds)
    {
        target = gun;
        rounds = null;
        if (!TryGetSlot(gun, MagazineSlot, out var slot))
        {
            if (TryComp<BallisticAmmoProviderComponent>(gun, out var tube))
                rounds = tube.Whitelist;
            else if (TryComp<RevolverAmmoProviderComponent>(gun, out var revolver))
                rounds = revolver.Whitelist;

            return rounds != null && !IsFilled(gun) && TakesRounds(gun);
        }

        if (slot.Item is { } loaded && TryComp<BallisticAmmoProviderComponent>(loaded, out var ballistic))
        {
            target = loaded;
            rounds = ballistic.Whitelist;
            if (rounds != null && ballistic.Count < ballistic.Capacity)
                return true;
        }

        if (slot.Whitelist == null || !IsCalm(ent))
            return false;

        // The emptiest magazine the mob carries for the gun. Empty ones count here.
        var floor = _minRounds;
        _minRounds = -1;
        _spares.Clear();
        _items.GetCarried(ent, slot.Whitelist, _spares);
        _minRounds = floor;

        var least = int.MaxValue;
        foreach (var spare in _spares)
        {
            if (!TryComp<BallisticAmmoProviderComponent>(spare, out var magazine)
                || magazine.Whitelist == null
                || magazine.Count >= magazine.Capacity
                || magazine.Count >= least)
                continue;

            least = magazine.Count;
            target = spare;
            rounds = magazine.Whitelist;
        }

        return least != int.MaxValue && rounds != null;
    }

    /// <summary>The whitelist of the loose rounds the gun fires, from the gun or the magazine in it.</summary>
    private bool TryGetRounds(EntityUid gun, [NotNullWhen(true)] out EntityWhitelist? rounds)
    {
        rounds = null;
        if (TryGetSlot(gun, MagazineSlot, out var slot))
            rounds = CompOrNull<BallisticAmmoProviderComponent>(slot.Item)?.Whitelist;
        else if (TryComp<BallisticAmmoProviderComponent>(gun, out var tube))
            rounds = tube.Whitelist;
        else if (TryComp<RevolverAmmoProviderComponent>(gun, out var revolver))
            rounds = revolver.Whitelist;

        return rounds != null;
    }

    /// <summary>
    /// True when the gun holds as many live rounds as it takes. Spent ones are cleared before it is filled.
    /// </summary>
    private bool IsFilled(EntityUid gun)
    {
        var count = new GetAmmoCountEvent();
        RaiseLocalEvent(gun, ref count);
        return GetAmmo(gun) >= count.Capacity;
    }

    /// <summary>True with no hostile, alert or threat.</summary>
    public bool IsCalm(EntityUid uid)
    {
        var now = _timing.CurTime;
        return !TryComp<MobSensesComponent>(uid, out var senses)
            || senses.Hostile == null && now >= senses.AlertUntil && now >= senses.ThreatUntil;
    }

    /// <summary>
    /// True when no ammo fits the gun, which is empty or as short of ammo as
    /// <see cref="MobInventoryComponent.RefillAt"/>, but an ammo box does and the position allows a reload.
    /// </summary>
    public bool CanRefill(EntityUid uid)
    {
        return TryGetHeldGun(uid, out var gun)
            && (IsEmpty(gun) || TryComp<MobInventoryComponent>(uid, out var comp) && GetAmmoState(uid) >= comp.RefillAt)
            && !TryFindAmmo(uid, gun, out _)
            && TryFindRefill(uid, out _, out _)
            && PositionAllowsReload(uid);
    }

    /// <summary>
    /// True when a mob with no fight on is short of ammo, or has put its dry gun away, and an ammo box fits. A
    /// failed search waits out the restock cooldown.
    /// </summary>
    public bool CanTopUp(EntityUid uid)
    {
        var now = _timing.CurTime;
        if (!TryComp<MobInventoryComponent>(uid, out var comp)
            || now < comp.NextTopUp
            || !IsCalm(uid)
            || TryGetHeldGun(uid, out _) && GetAmmoState(uid) < MobAmmoState.Low)
            return false;

        if (TryFindRefill(uid, out _, out _))
            return true;

        comp.NextTopUp = now + comp.RestockCooldown;
        return false;
    }

    /// <summary>
    /// Takes a box in reach into a hand and uses it on the magazine or gun, which starts the box's own round by
    /// round transfer. False when the box can't be taken or the last transfer into this target moved no round.
    /// </summary>
    public bool StartRefill(Entity<MobInventoryComponent> ent, EntityUid box, EntityUid target)
    {
        if (!_hands.IsHolding(ent.Owner, box))
        {
            if (!_items.IsFree(ent, box)
                || (_transform.GetWorldPosition(box) - _transform.GetWorldPosition(ent)).Length() > ent.Comp.Reach
                || !_items.OpenFor(ent, box))
                return false;

            FreeHand(ent);
            Unstow(box);
            if (!_hands.TryPickupAnyHand(ent, box, false, animate: false))
                return false;
        }

        if (HasComp<GunComponent>(target))
            ClearSpent(ent, target);

        var ammo = GetAmmo(target);
        if (ent.Comp.RefillTarget == target && ammo <= ent.Comp.RefillAmmo)
            return false;

        // The transfer needs the box in the active hand for as long as it runs.
        if (!_hands.IsHolding(ent.Owner, box, out var hand))
            return false;

        _hands.TrySetActiveHand(ent.Owner, hand.Name);
        ent.Comp.RefillTarget = target;
        ent.Comp.RefillAmmo = ammo;
        _interaction.InteractUsing(ent, box, target, Transform(ent).Coordinates, false, false);
        return true;
    }

    /// <summary>
    /// Ends a refill: the box goes into a bag or spare slot, the ammo is counted again and the gun readied.
    /// </summary>
    public void EndRefill(Entity<MobInventoryComponent> ent, EntityUid box)
    {
        ent.Comp.RefillTarget = null;
        ent.Comp.NextReserveCheck = TimeSpan.Zero;
        if (Exists(box) && _hands.IsHolding(ent.Owner, box))
            StowHeld(ent, box);

        if (TryGetHeldGun(ent, out var gun))
            Ready(ent, gun);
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
    /// Unwields the gun, then frees a hand by stowing a held item or dropping the active one. The gun is never
    /// dropped.
    /// </summary>
    public void FreeHand(EntityUid uid)
    {
        if (TryGetHeldGun(uid, out var gun) && TryComp<WieldableComponent>(gun, out var wieldable) && wieldable.Wielded)
            _wield.TryUnwield(gun, wieldable, uid, true);

        if (_hands.TryGetEmptyHand(uid, out _))
            return;

        var keep = gun.IsValid() ? gun : _hands.GetActiveItem(uid) ?? default;
        foreach (var held in _hands.EnumerateHeld(uid).ToArray())
        {
            if (held == keep)
                continue;

            if (TryComp<VirtualItemComponent>(held, out var placeholder))
            {
                // An unwield only queues the second hand's placeholder for deletion, so that hand is still taken.
                if (placeholder.BlockingEntity != gun || CompOrNull<WieldableComponent>(gun)?.Wielded == true)
                    continue;

                Unstow(held);
                return;
            }

            StowHeld(uid, held);
            return;
        }

        if (_hands.GetActiveItem(uid) != gun)
            _hands.TryDrop(uid, checkActionBlocker: false);
    }

    /// <summary>Puts away everything the mob holds, throwing what fits nowhere along <paramref name="away"/>.</summary>
    public void PutAwayHeld(EntityUid uid, Vector2 away, float distance)
    {
        if (TryGetHeldGun(uid, out var gun) && TryComp<WieldableComponent>(gun, out var wieldable) && wieldable.Wielded)
            _wield.TryUnwield(gun, wieldable, uid, true);

        foreach (var held in _hands.EnumerateHeld(uid).ToArray())
        {
            if (HasComp<VirtualItemComponent>(held))
                continue;

            if (CanStow(uid, held))
                StowHeld(uid, held);
            else if (_hands.TryDrop(uid, held, checkActionBlocker: false))
                _throwing.TryThrow(held, away * distance, 5f, uid, recoil: false);
        }
    }

    /// <summary>Whether a held item fits in a bag or spare slot.</summary>
    private bool CanStow(EntityUid uid, EntityUid item)
    {
        if (TryFindStow(uid, item, out _))
            return true;

        if (!TryComp<MobInventoryComponent>(uid, out var comp))
            return false;

        foreach (var slot in comp.SpareSlots)
        {
            if (_inventory.CanEquip(uid, item, slot, out _))
                return true;
        }

        return false;
    }

    /// <summary>Puts a held item in a bag or spare slot, else drops it at its feet. False if still held.</summary>
    public bool StowHeld(EntityUid uid, EntityUid item)
    {
        var stow = TryFindStow(uid, item, out var bag);
        TryComp<MobInventoryComponent>(uid, out var comp);
        string? spare = null;
        if (!stow && comp != null)
        {
            foreach (var slot in comp.SpareSlots)
            {
                if (!_inventory.CanEquip(uid, item, slot, out _))
                    continue;

                spare = slot;
                break;
            }
        }

        if (!_hands.TryDrop(uid, item, checkActionBlocker: false))
            return false;

        if (stow && _storage.Insert(bag, item, out _, playSound: false))
            return true;

        if (spare != null)
            _inventory.TryEquip(uid, item, spare, true, true);

        return true;
    }

    /// <summary>
    /// Moves an item from wherever it is into one of the mob's worn bags. False when no bag takes it.
    /// </summary>
    public bool TakeInto(EntityUid uid, EntityUid item)
    {
        if (!TryFindStow(uid, item, out var bag))
            return false;

        Unstow(item);
        return _storage.Insert(bag, item, out _, playSound: false);
    }

    /// <summary>Takes the item out of whatever container holds it.</summary>
    public void Unstow(EntityUid item)
    {
        if (_container.TryGetContainingContainer((item, null, null), out var holder))
            _container.Remove(item, holder, force: true);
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
                || (_transform.GetWorldPosition(item) - _transform.GetWorldPosition(ent)).Length() > ent.Comp.Reach
                || !_items.OpenFor(ent, item))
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

    /// <summary>Racks the gun if it needs it, makes its hand active and wields it.</summary>
    public void Ready(EntityUid uid, EntityUid gun)
    {
        if (GetAmmo(gun) > 0 && PumpNeedsRack(gun))
            RackPump(uid, gun);
        else if (GetAmmo(gun) > 0
                 && NeedsRack(gun)
                 && TryComp<ChamberMagazineAmmoProviderComponent>(gun, out var chamber))
        {
            if (chamber.BoltClosed == false)
                _gun.SetBoltClosed(gun, chamber, true, uid);
            else
                _interaction.UseInHandInteraction(uid, gun, false, false, false);
        }

        if (!_hands.IsHolding(uid, gun, out var hand))
            return;

        _hands.TrySetActiveHand(uid, hand.Name);
        if (!TryComp<WieldableComponent>(gun, out var wieldable) || wieldable.Wielded)
            return;

        FreeHand(uid);
        if (_wield.CanWield(gun, wieldable, uid, true))
            _wield.TryWield(gun, wieldable, uid);
    }
}

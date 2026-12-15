using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Content.Shared.Strip;
using Content.Shared.Strip.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Picks what a gathering mob goes for next and moves items into its bags.</summary>
public sealed partial class MobLootSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobInventorySystem _mobInventory = default!;
    [Dependency] private MobItemUseSystem _items = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobSupplySystem _supply = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedStrippableSystem _strippable = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const int Depth = 2;
    private const int NoRank = int.MaxValue;

    private readonly HashSet<Entity<MobStateComponent>> _bodies = new();
    private readonly HashSet<Entity<ItemComponent>> _floor = new();
    private readonly List<EntityUid> _carried = new();

    public override void Update(float frameTime)
    {
        if (!_ai.Running)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MobLootComponent, MobSensesComponent, ActiveNPCComponent>();
        while (query.MoveNext(out var uid, out var loot, out var senses, out _))
        {
            if (now < loot.NextScan)
                continue;

            loot.NextScan = now + loot.ScanInterval;
            if (senses.Hostile != null)
            {
                SetTarget(loot, null, null);
                continue;
            }

            Entity<MobLootComponent> ent = (uid, loot);
            if (loot.Body is { } body && CanLoot(ent, body)
                || loot.Item is { } item && CanTake(ent, item))
                continue;

            loot.Done.RemoveWhere(done => !Exists(done));
            var own = _transform.GetMapCoordinates(uid);
            if (loot.Bodies && FindBody(ent, own) is { } found)
            {
                SetTarget(loot, found, null);
                continue;
            }

            EntityUid? wanted = loot.Floor ? FindOnFloor(ent, own) : null;
            if (wanted == null && loot.Storage && now >= loot.NextStorageScan)
            {
                loot.NextStorageScan = now + loot.StorageScanInterval;
                wanted = FindInStorage(ent, own);
            }

            SetTarget(loot, null, wanted);
        }
    }

    private static void SetTarget(MobLootComponent loot, EntityUid? body, EntityUid? item)
    {
        if (loot.Body != body)
            loot.Taken = 0;

        loot.Body = body;
        loot.Item = item;
    }

    /// <summary>The nearest body in sight that the mob may loot and that holds something it wants.</summary>
    private EntityUid? FindBody(Entity<MobLootComponent> ent, MapCoordinates own)
    {
        var nearest = ent.Comp.Range;
        EntityUid? found = null;
        _bodies.Clear();
        _lookup.GetEntitiesInRange(own, ent.Comp.Range, _bodies);
        foreach (var body in _bodies)
        {
            var position = _transform.GetMapCoordinates(body);
            var distance = (position.Position - own.Position).Length();
            if (distance > nearest
                || !CanLoot(ent, body)
                || !_senses.CanSee(own, position))
                continue;

            nearest = distance;
            found = body;
        }

        return found;
    }

    /// <summary>The most wanted loose item in sight, the nearest of equals.</summary>
    private EntityUid? FindOnFloor(Entity<MobLootComponent> ent, MapCoordinates own)
    {
        var best = NoRank;
        var nearest = ent.Comp.Range;
        EntityUid? found = null;
        _floor.Clear();
        _lookup.GetEntitiesInRange(own, ent.Comp.Range, _floor, LookupFlags.Uncontained);
        foreach (var item in _floor)
        {
            var position = _transform.GetMapCoordinates(item);
            var distance = (position.Position - own.Position).Length();
            var rank = Rank(ent, item);
            if (rank > best
                || rank == best && distance > nearest
                || !CanTake(ent, item)
                || !_senses.CanSee(own, position))
                continue;

            best = rank;
            nearest = distance;
            found = item;
        }

        return found;
    }

    /// <summary>The most wanted item in storage on the mob's home grid, or its own grid.</summary>
    private EntityUid? FindInStorage(Entity<MobLootComponent> ent, MapCoordinates own)
    {
        var home = TryComp<MobLeashComponent>(ent, out var leash) && leash.HomeGrid != null
            ? leash.HomeGrid
            : Transform(ent).GridUid;
        if (home == null)
            return null;

        var best = NoRank;
        EntityUid? found = null;
        foreach (var point in _supply.GetPoints(home.Value))
        {
            if (!TryComp(point, out TransformComponent? xform)
                || xform.GridUid != home
                || !_supply.IsPoint(point, xform)
                || !_supply.MayUse(ent, point)
                || ent.Comp.Done.Contains(point))
                continue;

            var position = _transform.GetMapCoordinates(point, xform);
            if (position.MapId != own.MapId || (position.Position - own.Position).Length() > ent.Comp.StorageRange)
                continue;

            FindBest(ent, point, Depth, false, ref best, ref found);
        }

        return found;
    }

    /// <summary>Walks what the entity holds for the item the mob wants most.</summary>
    private void FindBest(Entity<MobLootComponent> ent, EntityUid uid, int depth, bool onBody, ref int best,
        ref EntityUid? found)
    {
        if (depth <= 0 || !TryComp<ContainerManagerComponent>(uid, out var manager))
            return;

        foreach (var container in _container.GetAllContainers(uid, manager))
        {
            foreach (var child in container.ContainedEntities)
            {
                var rank = Rank(ent, child);
                if (rank < best && (onBody ? Wants(ent, child) : CanTake(ent, child)))
                {
                    best = rank;
                    found = child;
                }

                FindBest(ent, child, depth - 1, onBody, ref best, ref found);
            }
        }
    }

    /// <summary>Whether the last start for this body or item is too recent for another one.</summary>
    public bool InSeekGap(MobLootComponent comp, EntityUid target)
    {
        return comp.Seeking == target && comp.SeekCount > 0 && _timing.CurTime - comp.LastSeek < comp.SeekGap;
    }

    /// <summary>
    /// Counts a start towards a body or item. After too many in a row that never reach it the mob is done with it.
    /// </summary>
    public void NoteSeek(Entity<MobLootComponent> ent, EntityUid target)
    {
        var comp = ent.Comp;
        if (comp.Seeking != target)
        {
            comp.Seeking = target;
            comp.SeekCount = 0;
        }

        comp.LastSeek = _timing.CurTime;
        if (++comp.SeekCount <= comp.SeekTries)
            return;

        comp.Seeking = null;
        comp.Done.Add(target);
        SetTarget(comp, null, null);
    }

    /// <summary>
    /// Whether the body is out of the fight, not an ally, not done with and holds something the mob wants.
    /// </summary>
    public bool CanLoot(Entity<MobLootComponent> ent, EntityUid body)
    {
        return body != ent.Owner
            && Exists(body)
            && !ent.Comp.Done.Contains(body)
            && HasComp<MobStateComponent>(body)
            && !_senses.IsFighting(body)
            && !_faction.IsEntityFriendly(ent.Owner, body)
            && TryFindOn(ent, body, out _);
    }

    /// <summary>Whether the mob wants the item, may take it and hasn't given up on it.</summary>
    public bool CanTake(Entity<MobLootComponent> ent, EntityUid item)
    {
        return Exists(item)
            && !ent.Comp.Done.Contains(item)
            && Wants(ent, item)
            && !_items.IsCarried(ent, item)
            && _items.IsFree(ent, item);
    }

    /// <summary>
    /// Picks the next item to take from the body and returns how long the take lasts. An item the body wears or
    /// holds takes as long as a strip of it, and the body's owner is warned as a strip warns them.
    /// </summary>
    public TimeSpan Begin(Entity<MobLootComponent> ent, EntityUid body)
    {
        ent.Comp.Pending = null;
        ent.Comp.Seeking = null;
        if (!CanLoot(ent, body) || !TryFindOn(ent, body, out var item))
            return ent.Comp.Interval;

        ent.Comp.Pending = item;
        return ent.Comp.StripTime ? StripTime(ent, body, item, ent.Comp.Interval) : ent.Comp.Interval;
    }

    /// <summary>
    /// How long taking the item off the body lasts, never less than <paramref name="least"/>. An item the body wears
    /// or holds takes as long as a strip of it, and the body's owner is warned as a strip warns them.
    /// </summary>
    public TimeSpan StripTime(EntityUid user, EntityUid body, EntityUid item, TimeSpan least)
    {
        if (Transform(item).ParentUid != body)
            return least;

        TimeSpan time;
        if (_inventory.TryGetContainingSlot(item, out var slot))
            time = slot.StripTime;
        else if (TryComp<StrippableComponent>(body, out var strippable))
            time = strippable.HandStripDelay;
        else
            return least;

        var (modified, stealth) = _strippable.GetStripTimeModifiers(user, body, item, time);
        if (!stealth)
        {
            var text = Loc.GetString("strippable-component-alert-owner",
                ("user", Identity.Entity(user, EntityManager)), ("item", item));
            _popup.PopupEntity(text, body, body, PopupType.Large);
        }

        return modified > least ? modified : least;
    }

    /// <summary>
    /// Moves one item from the body into the mob's bags. False when the mob is done with the body: nothing left
    /// that fits, the limit reached or the body out of reach.
    /// </summary>
    public bool TakeOne(Entity<MobLootComponent> ent, EntityUid body)
    {
        if (ent.Comp.Taken < ent.Comp.MaxItems
            && CanLoot(ent, body)
            && _interaction.InRangeUnobstructed(ent.Owner, body)
            && TryFindOn(ent, body, out var item))
        {
            // The body's items changed while the mob worked: the take starts over on the new one.
            if (ent.Comp.Pending != item)
                return true;

            if (Stow(ent, item))
            {
                ent.Comp.Taken++;
                return true;
            }
        }

        ent.Comp.Done.Add(body);
        SetTarget(ent.Comp, null, null);
        return false;
    }

    /// <summary>
    /// Takes the floor or stored item the mob walked to into its bags. The mob is done with it either way.
    /// </summary>
    public bool TakeItem(Entity<MobLootComponent> ent, EntityUid item)
    {
        var taken = CanTake(ent, item)
            && _interaction.InRangeUnobstructed(ent.Owner, _items.TryGetSupplyPoint(item, out var point) ? point : item)
            && _items.OpenFor(ent, item)
            && Stow(ent, item);

        if (!taken)
            ent.Comp.Done.Add(item);

        SetTarget(ent.Comp, null, null);
        return taken;
    }

    /// <summary>
    /// Puts the item in a bag, first dropping a carried item the mob wants less when nothing has room.
    /// </summary>
    private bool Stow(Entity<MobLootComponent> ent, EntityUid item)
    {
        if (_mobInventory.TakeInto(ent, item))
            return true;

        if (!MakeRoom(ent, Rank(ent, item), out var dropped))
            return false;

        if (_mobInventory.TakeInto(ent, item))
            return true;

        // Still no room, so the item that made way goes back.
        if (_mobInventory.TakeInto(ent, dropped))
            ent.Comp.Done.Remove(dropped);

        return false;
    }

    /// <summary>
    /// Drops the bagged item the mob wants least, when it wants it less than <paramref name="rank"/>. Weapons, ammo
    /// and whatever the mob holds are never dropped.
    /// </summary>
    private bool MakeRoom(Entity<MobLootComponent> ent, int rank, out EntityUid dropped)
    {
        dropped = default;
        if (!_inventory.TryGetContainerSlotEnumerator(ent.Owner, out var slots))
            return false;

        var worst = rank;
        EntityUid? drop = null;
        while (slots.MoveNext(out var slot))
        {
            foreach (var worn in slot.ContainedEntities)
            {
                if (!TryComp<StorageComponent>(worn, out var storage))
                    continue;

                foreach (var bagged in storage.Container.ContainedEntities)
                {
                    var own = Rank(ent, bagged);
                    if (own <= worst || IsArms(bagged))
                        continue;

                    worst = own;
                    drop = bagged;
                }
            }
        }

        if (drop == null)
            return false;

        dropped = drop.Value;
        _mobInventory.Unstow(dropped);
        ent.Comp.Done.Add(dropped);
        return true;
    }

    private bool IsArms(EntityUid item)
    {
        return HasComp<GunComponent>(item)
            || HasComp<MeleeWeaponComponent>(item)
            || HasComp<BallisticAmmoProviderComponent>(item)
            || HasComp<CartridgeAmmoComponent>(item);
    }

    /// <summary>Finds an item the mob wants in the body's hands, then in what it wears.</summary>
    private bool TryFindOn(Entity<MobLootComponent> ent, EntityUid body, out EntityUid item)
    {
        foreach (var held in _hands.EnumerateHeld(body))
        {
            if (!Wants(ent, held))
                continue;

            item = held;
            return true;
        }

        var best = NoRank;
        EntityUid? found = null;
        if (_inventory.TryGetContainerSlotEnumerator(body, out var slots))
        {
            while (slots.MoveNext(out var slot))
            {
                foreach (var worn in slot.ContainedEntities)
                {
                    var rank = Rank(ent, worn);
                    if (rank < best && Wants(ent, worn))
                    {
                        best = rank;
                        found = worn;
                    }

                    FindBest(ent, worn, Depth, true, ref best, ref found);
                }
            }
        }

        item = found ?? default;
        return found != null;
    }

    /// <summary>Whether the item is in the mob's wants and the mob doesn't carry enough of its kind yet.</summary>
    private bool Wants(Entity<MobLootComponent> ent, EntityUid item)
    {
        var rank = Rank(ent, item);
        if (rank == NoRank)
            return false;

        var want = ent.Comp.Wants[rank];
        return want.Max == int.MaxValue || CountCarried(ent, want.Whitelist) < want.Max;
    }

    /// <summary>The index of the first want the item matches. Lower is wanted more.</summary>
    private int Rank(Entity<MobLootComponent> ent, EntityUid item)
    {
        if (HasComp<VirtualItemComponent>(item) || HasComp<UnremoveableComponent>(item))
            return NoRank;

        for (var i = 0; i < ent.Comp.Wants.Count; i++)
        {
            if (_whitelist.IsWhitelistPass(ent.Comp.Wants[i].Whitelist, item))
                return i;
        }

        return NoRank;
    }

    /// <summary>How many items the mob holds or wears, bags included, that pass the whitelist.</summary>
    private int CountCarried(EntityUid uid, EntityWhitelist whitelist)
    {
        _carried.Clear();
        foreach (var held in _hands.EnumerateHeld(uid))
        {
            _carried.Add(held);
        }

        if (_inventory.TryGetContainerSlotEnumerator(uid, out var slots))
        {
            while (slots.MoveNext(out var slot))
            {
                foreach (var worn in slot.ContainedEntities)
                {
                    _carried.Add(worn);
                    if (!TryComp<StorageComponent>(worn, out var storage))
                        continue;

                    foreach (var bagged in storage.Container.ContainedEntities)
                    {
                        _carried.Add(bagged);
                    }
                }
            }
        }

        var count = 0;
        foreach (var carried in _carried)
        {
            if (_whitelist.IsWhitelistPass(whitelist, carried))
                count++;
        }

        return count;
    }
}

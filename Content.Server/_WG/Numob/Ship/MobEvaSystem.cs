using System.Linq;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server.Atmos.Components;
using Content.Server.Storage.EntitySystems;
using Content.Shared.Atmos.Components;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.GameTicking;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.Ship;

/// <summary>
/// Has a ship's crewman fetch the pressure gear aboard, wear it, switch his magboots and jetpack and put the gear
/// back after. The crew's own EVA system runs his internals once he is dressed.
/// </summary>
public sealed partial class MobEvaSystem : EntitySystem
{
    private const int SearchDepth = 2;

    [Dependency] private EntityStorageSystem _entityStorage = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private ItemToggleSystem _toggle = default!;
    [Dependency] private MobInventorySystem _mobInventory = default!;
    [Dependency] private MobItemUseSystem _items = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobSupplySystem _supply = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedJetpackSystem _jetpack = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGCrewAlertSystem _alert = default!;
    [Dependency] private WGCrewEvaSystem _crewEva = default!;
    [Dependency] private WGCrewPlannerSystem _planner = default!;
    [Dependency] private WGCrewReadinessSystem _readiness = default!;
    [Dependency] private MobShipNeedsSystem _needs = default!;
    [Dependency] private WGCrewSystem _crew = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;

    private readonly Dictionary<EntityUid, (TimeSpan Until, List<EntityUid> Items)> _gear = new();
    private readonly Dictionary<EntityUid, (EntityUid Mob, TimeSpan Until)> _claims = new();
    private readonly HashSet<EntityUid> _bare = new();
    private readonly Dictionary<EntityUid, EntityUid> _homes = new();
    private readonly List<(EntityUid Item, string Slot)> _worn = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _gear.Clear();
        _claims.Clear();
        _bare.Clear();
        _homes.Clear();
    }

    /// <summary>Whether the crewman has a reason to be in pressure gear now.</summary>
    public bool ShouldDress(Entity<MobEvaComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, false)
            || !TryComp<WGCrewComponent>(ent, out var crew)
            || _crewEva.IsImmune(ent)
            || _crew.HomeGrid(ent, crew) is not { } grid
            || !TryComp<MapGridComponent>(grid, out var hull))
            return false;

        var comp = ent.Comp;
        if (!Wanted((ent, comp), crew, (grid, hull)))
            return false;

        comp.LastWanted = _timing.CurTime;
        return true;
    }

    private bool Wanted(Entity<MobEvaComponent> ent, WGCrewComponent crew, Entity<MapGridComponent> grid)
    {
        var comp = ent.Comp;
        var xform = Transform(ent);
        if (xform.GridUid == null
            || xform.GridUid == grid.Owner && !Breathable(grid, xform.Coordinates, comp))
            return true;

        var ships = comp.DressOnAlert ? _alert.GetHostileShips(grid, crew.Group) : Array.Empty<EntityUid>();
        if (_weapons.IsStationCrew(ent))
        {
            if (crew.Post is { } post && post.EntityId == grid.Owner && !Breathable(grid, post, comp))
                return true;

            if (ships.Length == 0)
                return false;

            var own = _transform.GetWorldPosition(grid);
            foreach (var ship in ships)
            {
                if (TerminatingOrDeleted(ship)
                    || (_transform.GetWorldPosition(ship) - own).Length() <= comp.StationRange)
                    return false;
            }

            return true;
        }

        return ships.Length > 0
            || comp.DressOnBattle && _readiness.Readiness(grid) == WGCrewReadiness.Battle
            || comp.DressOnDamage && _needs.IsDamaged(grid, crew.Group);
    }

    private bool Breathable(Entity<MapGridComponent> grid, EntityCoordinates coordinates, MobEvaComponent comp)
    {
        return _planner.HasBreathableAir(grid, _map.CoordinatesToTile(grid, grid.Comp, coordinates), comp.Contaminants);
    }

    /// <summary>
    /// Whether the crewman should look for a piece now: he has a reason to dress and his last search is old enough.
    /// </summary>
    public bool WantsGear(Entity<MobEvaComponent?> ent)
    {
        return Resolve(ent, ref ent.Comp, false) && _timing.CurTime >= ent.Comp.NextSearch && ShouldDress(ent);
    }

    /// <summary>
    /// Whether the ship has been safe long enough for the crewman to put back gear he took from storage.
    /// </summary>
    public bool ShouldReturn(Entity<MobEvaComponent?> ent)
    {
        return Resolve(ent, ref ent.Comp, false)
            && ent.Comp.ReturnGear
            && ent.Comp.Taken.Count > 0
            && !ShouldDress(ent)
            && _timing.CurTime >= ent.Comp.LastWanted + TimeSpan.FromSeconds(ent.Comp.ReturnDelay);
    }

    /// <summary>The nearest free piece aboard for the first piece he lacks that has one. Reserves it for him.</summary>
    public bool TryFind(Entity<MobEvaComponent?> ent, out EntityUid item)
    {
        item = default;
        if (!Resolve(ent, ref ent.Comp, false))
            return false;

        var comp = ent.Comp;
        var now = _timing.CurTime;
        if (now < comp.NextSearch || _crew.HomeGrid(ent) is not { } grid)
            return false;

        var rejected = CompOrNull<MobItemUseComponent>(ent)?.Rejected;
        var gear = Gear(grid, comp);
        var own = _transform.GetMapCoordinates(ent);
        foreach (var piece in comp.Pieces)
        {
            if (Worn(ent, comp, piece)
                || comp.AfterSuit.Contains(piece) && !Worn(ent, comp, MobEvaPiece.Suit)
                || piece == MobEvaPiece.Helmet && FitOwnHelmet(ent, comp)
                || piece == MobEvaPiece.Suit && !SuitTurn(ent, comp, grid)
                || !HasRoom(ent, comp, piece))
                continue;

            var nearest = float.MaxValue;
            foreach (var candidate in gear)
            {
                if (!Exists(candidate)
                    || Classify(candidate, comp) != piece
                    || _claims.TryGetValue(candidate, out var claim)
                    && claim.Mob != ent.Owner && now < claim.Until && Exists(claim.Mob)
                    || Skipped(rejected, candidate, now)
                    || _items.TryGetSupplyPoint(candidate, out var holder) && Skipped(rejected, holder, now)
                    || !_items.IsFree(ent, candidate)
                    || Transform(candidate).GridUid != grid)
                    continue;

                var position = _transform.GetMapCoordinates(candidate);
                var distance = (position.Position - own.Position).Length();
                if (position.MapId != own.MapId || distance >= nearest)
                    continue;

                nearest = distance;
                item = candidate;
            }

            if (nearest == float.MaxValue)
                continue;

            _claims[item] = (ent, now + TimeSpan.FromSeconds(comp.ClaimTime));
            return true;
        }

        item = default;
        comp.NextSearch = now + TimeSpan.FromSeconds(comp.SearchCooldown);
        return false;
    }

    /// <summary>
    /// Whether the crewman may take a suit: his role gets them first, or every living hand of those roles aboard has
    /// one.
    /// </summary>
    private bool SuitTurn(EntityUid mob, MobEvaComponent comp, EntityUid grid)
    {
        if (!TryComp<WGCrewComponent>(mob, out var own) || own.Role is { } role && comp.SuitFirst.Contains(role))
            return true;

        var query = EntityQueryEnumerator<MobEvaComponent, WGCrewComponent>();
        while (query.MoveNext(out var uid, out var other, out var crew))
        {
            if (crew.Group == own.Group
                && crew.Role is { } first
                && comp.SuitFirst.Contains(first)
                && _crew.HomeGrid(uid, crew) == grid
                && _mobState.IsAlive(uid)
                && !Worn(uid, other, MobEvaPiece.Suit))
                return false;
        }

        return true;
    }

    private static bool Skipped(Dictionary<EntityUid, TimeSpan>? rejected, EntityUid uid, TimeSpan now)
    {
        return rejected != null && rejected.TryGetValue(uid, out var until) && now < until;
    }

    /// <summary>The next piece of taken gear to put back, last put on first, and the storage it goes to.</summary>
    public bool TryFindReturn(Entity<MobEvaComponent?> ent, out EntityUid item, out EntityCoordinates coordinates)
    {
        item = default;
        coordinates = default;
        if (!Resolve(ent, ref ent.Comp, false) || !ShouldReturn(ent))
            return false;

        var comp = ent.Comp;
        var best = -1;
        foreach (var (taken, origin) in comp.Taken.ToArray())
        {
            if (!_items.IsCarried(ent, taken) || !Exists(origin))
            {
                comp.Taken.Remove(taken);
                continue;
            }

            var order = Classify(taken, comp) is { } piece ? comp.Pieces.IndexOf(piece) : comp.Pieces.Count;
            if (order <= best)
                continue;

            best = order;
            item = taken;
            coordinates = Transform(origin).Coordinates;
        }

        return best >= 0;
    }

    /// <summary>
    /// Puts the piece in his hand on, in the first of its slots that takes it. What it displaces is taken off and
    /// remembered. Also puts back on something he took off earlier.
    /// </summary>
    public bool PutOn(Entity<MobEvaComponent?> ent, EntityUid item)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return false;

        var comp = ent.Comp;
        _claims.Remove(item);
        if (comp.Dropped.Remove(item, out var before))
            return _inventory.TryEquip(ent, item, before, silent: true);

        if (Classify(item, comp) is not { } piece || !comp.Slots.TryGetValue(piece, out var slots))
            return false;

        // Taking a suit off drops what hangs from it, so everything worn is noted and put back after.
        _worn.Clear();
        if (_inventory.TryGetContainerSlotEnumerator(ent.Owner, out var all))
        {
            while (all.MoveNext(out var container))
            {
                if (container.ContainedEntity is { } worn)
                    _worn.Add((worn, container.ID));
            }
        }

        foreach (var slot in slots)
        {
            EntityUid? old = null;
            if (_inventory.TryGetSlotEntity(ent, slot, out var current))
            {
                if (Is(current.Value, piece, comp))
                    return false;

                if (!comp.Displaces.Contains(piece) && !GoesToHand(current.Value, piece, comp)
                    || !_inventory.TryUnequip(ent, slot, silent: true))
                    continue;

                old = current;
            }

            var equipped = _inventory.TryEquip(ent, item, slot, silent: true);
            if (!equipped && old != null)
                _inventory.TryEquip(ent, old.Value, slot, silent: true);

            foreach (var (worn, name) in _worn)
            {
                if (worn != old && Exists(worn) && !_items.IsCarried(ent, worn))
                    _inventory.TryEquip(ent, worn, name, silent: true);
            }

            if (!equipped)
                continue;

            if (_homes.TryGetValue(item, out var origin))
                comp.Taken[item] = origin;

            // A rifle the tank took the place of stays with him, in his hand.
            if (old != null && !(GoesToHand(old.Value, piece, comp) && _hands.TryPickupAnyHand(ent, old.Value)))
                comp.Dropped[old.Value] = slot;

            if (piece == MobEvaPiece.Suit)
                FitOwnHelmet(ent, comp);

            return true;
        }

        return false;
    }

    /// <summary>
    /// Takes a piece off and puts it in the storage it came from, then puts back on what it had displaced.
    /// </summary>
    public bool PutBack(Entity<MobEvaComponent?> ent, EntityUid item)
    {
        if (!Resolve(ent, ref ent.Comp, false)
            || !ent.Comp.Taken.TryGetValue(item, out var origin)
            || !Exists(origin)
            || !_interaction.InRangeUnobstructed(ent.Owner, origin))
            return false;

        var comp = ent.Comp;
        comp.Taken.Remove(item);
        if (!_items.IsCarried(ent, item))
            return true;

        if (_inventory.TryGetContainingSlot(item, out var slot))
        {
            if (!_inventory.TryUnequip(ent, slot.Name, silent: true))
                return false;
        }
        else
        {
            _mobInventory.Unstow(item);
        }

        _entityStorage.Insert(item, origin);
        foreach (var (dropped, name) in comp.Dropped.ToArray())
        {
            if (!Exists(dropped))
            {
                comp.Dropped.Remove(dropped);
                continue;
            }

            var stored = _items.TryGetSupplyPoint(dropped, out var point);
            if (_inventory.TryGetSlotEntity(ent, name, out _)
                || !_items.IsFree(ent, dropped)
                || !_interaction.InRangeUnobstructed(ent.Owner, stored ? point : dropped)
                || !_items.OpenFor(ent, dropped))
                continue;

            _mobInventory.Unstow(dropped);
            if (_inventory.TryEquip(ent, dropped, name, silent: true))
                comp.Dropped.Remove(dropped);
        }

        // The last piece from this storage is back: shut it, as he found it.
        if (!comp.Taken.ContainsValue(origin))
            _entityStorage.TryCloseStorage(origin);

        return true;
    }

    /// <summary>
    /// Puts up the helmet of the suit he wears, taking off a hat that is in its way. True when his head is covered
    /// after.
    /// </summary>
    private bool FitOwnHelmet(Entity<MobEvaComponent?> ent, MobEvaComponent comp)
    {
        if (!comp.Slots.TryGetValue(MobEvaPiece.Suit, out var suits)
            || !comp.Slots.TryGetValue(MobEvaPiece.Helmet, out var heads))
            return false;

        foreach (var slot in suits)
        {
            if (!_inventory.TryGetSlotEntity(ent, slot, out var suit)
                || !TryComp<ToggleableClothingComponent>(suit, out var toggleable)
                || toggleable.Container is not { } container)
                continue;

            foreach (var (attached, head) in toggleable.ClothingUids)
            {
                if (!heads.Contains(head) || !container.Contains(attached))
                    continue;

                if (_inventory.TryGetSlotEntity(ent, head, out var hat) && HasComp<ItemComponent>(hat))
                {
                    if (!_inventory.TryUnequip(ent, head, silent: true))
                        return false;

                    comp.Dropped[hat.Value] = head;
                }

                _crewEva.FitSuitHelmet(ent);
                return Worn(ent, comp, MobEvaPiece.Helmet);
            }
        }

        return false;
    }

    private bool Worn(EntityUid mob, MobEvaComponent comp, MobEvaPiece piece)
    {
        if (!comp.Slots.TryGetValue(piece, out var slots))
            return true;

        foreach (var slot in slots)
        {
            if (_inventory.TryGetSlotEntity(mob, slot, out var worn) && Is(worn.Value, piece, comp))
                return true;
        }

        return false;
    }

    /// <summary>Whether a slot for the piece is empty, or the piece may take the place of what is worn there.</summary>
    private bool HasRoom(EntityUid mob, MobEvaComponent comp, MobEvaPiece piece)
    {
        if (!comp.Slots.TryGetValue(piece, out var slots))
            return false;

        foreach (var slot in slots)
        {
            if (!_inventory.TryGetSlotContainer(mob, slot, out var container, out _))
                continue;

            if (container.ContainedEntity is not { } worn
                || comp.Displaces.Contains(piece)
                || GoesToHand(worn, piece, comp))
                return true;
        }

        return false;
    }

    /// <summary>Whether the piece moves this worn item, which is no piece itself, out of its slot into his hand.</summary>
    private bool GoesToHand(EntityUid worn, MobEvaPiece piece, MobEvaComponent comp)
    {
        return comp.ToHand.Contains(piece) && Classify(worn, comp) == null && !HasComp<GasTankComponent>(worn);
    }

    /// <summary>Whether the entity does the piece's job when worn.</summary>
    private bool Is(EntityUid uid, MobEvaPiece piece, MobEvaComponent comp)
    {
        return piece switch
        {
            MobEvaPiece.Suit or MobEvaPiece.Helmet => TryComp<PressureProtectionComponent>(uid, out var pressure)
                && pressure.LowPressureMultiplier >= comp.MinProtection,
            MobEvaPiece.Mask => HasComp<BreathToolComponent>(uid),
            MobEvaPiece.Tank => HasComp<GasTankComponent>(uid) && !HasComp<JetpackComponent>(uid),
            MobEvaPiece.Magboots => HasComp<MagbootsComponent>(uid),
            MobEvaPiece.Jetpack => HasComp<JetpackComponent>(uid),
            _ => false,
        };
    }

    /// <summary>Which piece a loose item is, if any. A suit's own helmet and an empty tank are none.</summary>
    private MobEvaPiece? Classify(EntityUid uid, MobEvaComponent comp)
    {
        if (HasComp<AttachedClothingComponent>(uid))
            return null;

        if (HasComp<JetpackComponent>(uid))
            return MobEvaPiece.Jetpack;

        if (TryComp<GasTankComponent>(uid, out var gas))
            return _crewEva.IsUsableSpare(uid, gas) ? MobEvaPiece.Tank : null;

        if (HasComp<MagbootsComponent>(uid))
            return MobEvaPiece.Magboots;

        if (!TryComp<ClothingComponent>(uid, out var clothing))
            return null;

        if (clothing.Slots.HasFlag(SlotFlags.MASK))
            return Is(uid, MobEvaPiece.Mask, comp) ? MobEvaPiece.Mask : null;

        if (!Is(uid, MobEvaPiece.Suit, comp))
            return null;

        if (clothing.Slots.HasFlag(SlotFlags.OUTERCLOTHING))
            return MobEvaPiece.Suit;

        return clothing.Slots.HasFlag(SlotFlags.HEAD) ? MobEvaPiece.Helmet : null;
    }

    /// <summary>
    /// The pressure gear lying on the ship or stored in its lockers, read again when the list is old.
    /// </summary>
    private List<EntityUid> Gear(EntityUid grid, MobEvaComponent comp)
    {
        var now = _timing.CurTime;
        if (_gear.TryGetValue(grid, out var known) && now < known.Until)
            return known.Items;

        var items = known.Items ?? new List<EntityUid>();
        items.Clear();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (HasComp<ItemComponent>(child) && Classify(child, comp) != null)
                items.Add(child);
        }

        foreach (var point in _supply.GetPoints(grid))
        {
            if (TryComp(point, out TransformComponent? xform) && xform.GridUid == grid && _supply.IsPoint(point, xform))
                AddInside(point, point, SearchDepth, comp, items);
        }

        _gear[grid] = (now + TimeSpan.FromSeconds(comp.GearRefresh), items);
        if (_bare.Add(grid))
        {
            var suits = items.Count(item => Classify(item, comp) == MobEvaPiece.Suit);
            if (suits == 0)
                Log.Info($"No pressure suit aboard {ToPrettyString(grid)}: its crew cannot dress for a hull breach.");
        }

        return items;
    }

    /// <summary>
    /// Lists the gear inside a storage and notes that storage as each piece's home, for putting it back.
    /// </summary>
    private void AddInside(EntityUid uid, EntityUid point, int depth, MobEvaComponent comp, List<EntityUid> items)
    {
        if (!TryComp<ContainerManagerComponent>(uid, out var manager))
            return;

        foreach (var container in _container.GetAllContainers(uid, manager))
        {
            foreach (var child in container.ContainedEntities)
            {
                if (Classify(child, comp) != null)
                {
                    items.Add(child);
                    _homes[child] = point;
                }
                else if (depth > 1)
                {
                    AddInside(child, point, depth - 1, comp, items);
                }
            }
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_ai.Running)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MobEvaComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (now < comp.NextToggle)
                continue;

            comp.NextToggle = now + TimeSpan.FromSeconds(comp.ToggleInterval);
            if (!_mobState.IsAlive(uid))
                continue;

            // Magboots hold him to a deck that has lost its gravity. A jetpack is for open space only.
            var gravity = HasGravity(xform.GridUid) || HasGravity(xform.MapUid);
            if (Find(uid, comp, MobEvaPiece.Magboots) is { } magboots)
                _toggle.TrySetActive(magboots, xform.GridUid != null && !gravity, uid);

            if (Find(uid, comp, MobEvaPiece.Jetpack) is { } pack && TryComp<JetpackComponent>(pack, out var jetpack))
                _jetpack.SetEnabled(pack, jetpack, xform.GridUid == null && !gravity, uid);
        }
    }

    private bool HasGravity(EntityUid? uid)
    {
        return TryComp<GravityComponent>(uid, out var gravity) && gravity.Enabled;
    }

    private EntityUid? Find(EntityUid mob, MobEvaComponent comp, MobEvaPiece piece)
    {
        if (!comp.Slots.TryGetValue(piece, out var slots))
            return null;

        foreach (var slot in slots)
        {
            if (_inventory.TryGetSlotEntity(mob, slot, out var worn) && Is(worn.Value, piece, comp))
                return worn;
        }

        return null;
    }
}

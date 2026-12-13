using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC.Pathfinding;
using Content.Server.EntityEffects.EffectConditions;
using Content.Server.EntityEffects.Effects;
using Content.Shared.EntityEffects;
using Content.Shared.GameTicking;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Whitelist;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Stack;
using Content.Shared.Stacks;
using Content.Server.Storage.Components;
using Content.Server.Storage.EntitySystems;
using Content.Shared.Lock;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Content.Shared.Damage;
using Content.Server.Medical.Components;
using Content.Server.PowerCell;
using Content.Shared._Onyx.Wounds;
using Content.Shared.Medical;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Server._WG.Numob;

/// <summary>Finds items a mob carries or sees that pass a whitelist, and tracks rejects and throw cooldowns.</summary>
public sealed partial class MobItemUseSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private PathfindingSystem _pathfinding = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private BloodstreamSystem _bloodstream = default!;
    [Dependency] private StackSystem _stack = default!;
    [Dependency] private EntityStorageSystem _entityStorage = default!;
    [Dependency] private LockSystem _lock = default!;
    [Dependency] private MobSupplySystem _supply = default!;
    [Dependency] private PowerCellSystem _powerCell = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const int SweepAt = 64;
    private const int SearchDepth = 2;

    private readonly HashSet<Entity<ItemComponent>> _items = new();
    private readonly Dictionary<EntityUid, TimeSpan> _thrownAt = new();
    private readonly List<EntityWhitelist> _expiredSearches = new();
    private readonly List<EntityUid> _expiredRejects = new();

    private const float LowBlood = 0.9f;
    private readonly List<EntityUid> _expired = new();

    /// <summary>Set around a search. Above zero, skips any gun and any melee weapon with less total damage.</summary>
    public float MinMeleeDamage;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        SubscribeLocalEvent<HyposprayComponent, MobItemCandidateEvent>(OnHyposprayCandidate);
        SubscribeLocalEvent<HealingComponent, MobItemCandidateEvent>(OnHealingCandidate);
        SubscribeLocalEvent<MeleeWeaponComponent, MobItemCandidateEvent>(OnMeleeCandidate);
        SubscribeLocalEvent<DefibrillatorComponent, MobItemCandidateEvent>(OnDefibrillatorCandidate);
    }

    /// <summary>A defibrillator with no charge for a shock is no use.</summary>
    private void OnDefibrillatorCandidate(Entity<DefibrillatorComponent> ent, ref MobItemCandidateEvent args)
    {
        if (!_powerCell.HasActivatableCharge(ent) || !_powerCell.HasDrawCharge(ent))
            args.Cancelled = true;
    }

    private void OnMeleeCandidate(Entity<MeleeWeaponComponent> ent, ref MobItemCandidateEvent args)
    {
        if (MinMeleeDamage > 0f
            && (HasComp<GunComponent>(ent) || ent.Comp.Damage.GetTotal().Float() < MinMeleeDamage))
            args.Cancelled = true;
    }

    /// <summary>True when the mob holds or wears an item that passes the whitelist.</summary>
    public bool Carries(Entity<MobItemUseComponent> ent, EntityWhitelist whitelist)
    {
        return Search(ent, whitelist, false, out _);
    }

    /// <summary>
    /// Set while a search is for an item to treat someone else with, so healing items are judged for them.
    /// </summary>
    public EntityUid? TreatFor;

    private void OnHealingCandidate(Entity<HealingComponent> ent, ref MobItemCandidateEvent args)
    {
        var patient = TreatFor ?? args.User;
        if (ent.Comp.DamageContainers is { } containers
            && TryComp<DamageableComponent>(patient, out var damageable)
            && damageable.DamageContainerID is { } container
            && !containers.Contains(container)
            || !Treats(ent.Comp, patient))
            args.Cancelled = true;
    }

    /// <summary>
    /// Whether the healing item helps the mob now: it restores lost blood, heals a damage type it has, or stops the
    /// bleeding of a body with wounds. Bleeding alone starts no treatment on a body without them.
    /// </summary>
    public bool Treats(HealingComponent healing, EntityUid user)
    {
        if (TryComp<BloodstreamComponent>(user, out var blood)
            && (healing.BloodlossModifier < 0f && blood.BleedAmount > 0f && HasComp<WoundHostComponent>(user)
                || healing.ModifyBloodLevel > 0f && _bloodstream.GetBloodLevelPercentage(user, blood) < LowBlood))
            return true;

        if (!TryComp<DamageableComponent>(user, out var damageable))
            return false;

        foreach (var (type, amount) in healing.Damage.DamageDict)
        {
            if (amount < 0 && damageable.Damage.DamageDict.TryGetValue(type, out var has) && has > 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The item to take in place of a stack the mob doesn't carry: one split off it, so the rest stays for others.
    /// </summary>
    public EntityUid TakeOneOf(EntityUid uid, EntityUid item)
    {
        if (IsCarried(uid, item) || !TryComp<StackComponent>(item, out var stack) || stack.Count <= 1)
            return item;

        return _stack.Split(item, 1, Transform(uid).Coordinates, stack) ?? item;
    }

    private void OnHyposprayCandidate(Entity<HyposprayComponent> ent, ref MobItemCandidateEvent args)
    {
        if (!_solutions.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out _, out var solution)
            || solution.Volume <= 0
            || !Heals(solution))
            args.Cancelled = true;
    }

    /// <summary>
    /// Whether the reagents' health effects, weighted by quantity, heal on balance, so a hypo of toxin is never taken
    /// for medicine. Effects that need a reagent threshold, such as an overdose, are left out.
    /// </summary>
    private bool Heals(Solution solution)
    {
        var total = 0f;
        foreach (var (reagent, quantity) in solution.Contents)
        {
            if (!_proto.TryIndex<ReagentPrototype>(reagent.Prototype, out var prototype)
                || prototype.Metabolisms == null)
                continue;

            foreach (var entry in prototype.Metabolisms.Values)
            {
                foreach (var effect in entry.Effects)
                {
                    if (Overdose(effect))
                        continue;

                    var damage = effect switch
                    {
                        HealthChange health => health.Damage.GetTotal().Float(),
                        EvenHealthChange even => even.Damage.Values.Sum(amount => amount.Float()),
                        _ => 0f,
                    };

                    total += damage * quantity.Float();
                }
            }
        }

        return total < 0f;
    }

    private static bool Overdose(EntityEffect effect)
    {
        if (effect.Conditions == null)
            return false;

        foreach (var condition in effect.Conditions)
        {
            if (condition is ReagentThreshold threshold && threshold.Min > 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when the item is carried by the mob, lies loose or is in a supply point, so taking it robs no one.
    /// </summary>
    public bool IsFree(EntityUid uid, EntityUid item)
    {
        return Exists(item)
            && (!_container.IsEntityInContainer(item)
                || IsCarried(uid, item)
                || TryGetSupplyPoint(item, out var point) && _supply.MayUse(uid, point));
    }

    /// <summary>The supply point the item is stored in, directly or inside a box.</summary>
    public bool TryGetSupplyPoint(EntityUid item, out EntityUid point)
    {
        point = default;
        if (!_container.TryGetOuterContainer(item, Transform(item), out var container)
            || !_supply.IsPoint(container.Owner))
            return false;

        point = container.Owner;
        return true;
    }

    /// <summary>
    /// Unlocks the storage the item is in and opens a closed locker or crate, which puts its contents on the floor.
    /// True when the item can be taken: it was in none, or the storage is unlocked and open now.
    /// </summary>
    public bool OpenFor(EntityUid uid, EntityUid item)
    {
        if (!TryGetSupplyPoint(item, out var point))
            return true;

        if (!_supply.MayUse(uid, point))
            return false;

        if (_supply.IsLocked(point))
            _lock.Unlock(point, uid);

        return !TryComp<EntityStorageComponent>(point, out var storage)
            || storage.Open
            || _entityStorage.TryOpenStorage(uid, point, true);
    }

    /// <summary>Where the mob goes to take the item: the item, or the supply point that holds it.</summary>
    public EntityCoordinates TakeSpot(EntityUid item)
    {
        return Transform(TryGetSupplyPoint(item, out var point) ? point : item).Coordinates;
    }

    /// <summary>
    /// A matching item in the nearest supply point on the mob's home grid, or its own grid. Only out of a fight.
    /// </summary>
    private bool SearchSupplies(Entity<MobItemUseComponent> ent, EntityWhitelist whitelist, MapCoordinates own,
        out EntityUid item)
    {
        item = default;
        var home = TryComp<MobLeashComponent>(ent, out var leash) && leash.HomeGrid != null
            ? leash.HomeGrid
            : Transform(ent).GridUid;
        if (home == null || ent.Comp.SupplyRange <= 0f)
            return false;

        // Only out of a fight: a mob never walks off to a locker with a hostile known, an alert up or a hit just taken.
        var now = _timing.CurTime;
        if (TryComp<MobSensesComponent>(ent, out var senses)
            && (senses.Hostile != null || now < senses.AlertUntil || now < senses.ThreatUntil))
            return false;

        var nearest = ent.Comp.SupplyRange;
        var found = false;
        foreach (var point in _supply.GetPoints(home.Value))
        {
            // The list is made once: a point may be gone or moved off the grid since.
            if (!TryComp(point, out TransformComponent? xform)
                || ent.Comp.Rejected.TryGetValue(point, out var until) && now < until
                || xform.GridUid != home
                || !_supply.IsPoint(point, xform)
                || !_supply.MayUse(ent, point))
                continue;

            var position = _transform.GetMapCoordinates(point, xform);
            var distance = (position.Position - own.Position).Length();
            if (position.MapId != own.MapId
                || distance > nearest
                || !TryFindInside(ent, whitelist, point, SearchDepth, out var inside)
                || inside == point)
                continue;

            nearest = distance;
            item = inside;
            found = true;
        }

        return found;
    }

    /// <summary>
    /// Finds an item that passes the whitelist. A failed search waits out its cooldown, which it starts unless
    /// <paramref name="remember"/> is false.
    /// </summary>
    public bool TryFindItem(
        Entity<MobItemUseComponent> ent,
        EntityWhitelist whitelist,
        bool allowGround,
        out EntityUid item,
        bool remember = true)
    {
        item = default;
        var now = _timing.CurTime;
        if (ent.Comp.FailedSearches.TryGetValue(whitelist, out var until) && now < until
            || !TryComp<HandsComponent>(ent, out var hands)
            || hands.Count == 0)
            return false;

        if (Search(ent, whitelist, allowGround, out item))
            return true;

        if (!remember)
            return false;

        _expiredSearches.Clear();
        foreach (var (key, expires) in ent.Comp.FailedSearches)
        {
            if (now >= expires)
                _expiredSearches.Add(key);
        }

        foreach (var key in _expiredSearches)
        {
            ent.Comp.FailedSearches.Remove(key);
        }

        _expiredSearches.Clear();
        ent.Comp.FailedSearches[whitelist] = now + ent.Comp.Cooldown;
        return false;
    }

    /// <summary>Checks held items, then worn items two levels deep, then the nearest visible floor item.</summary>
    private bool Search(Entity<MobItemUseComponent> ent, EntityWhitelist whitelist, bool allowGround,
        out EntityUid item)
    {
        foreach (var held in _hands.EnumerateHeld(ent.Owner))
        {
            if (!IsCandidate(ent, whitelist, held))
                continue;

            item = held;
            return true;
        }

        if (_inventory.TryGetContainerSlotEnumerator(ent.Owner, out var slots))
        {
            while (slots.MoveNext(out var slot))
            {
                foreach (var worn in slot.ContainedEntities)
                {
                    if (TryFindInside(ent, whitelist, worn, SearchDepth, out item))
                        return true;
                }
            }
        }

        item = default;
        return allowGround && TryFindLoose(ent, whitelist, out item);
    }

    /// <summary>Finds the nearest visible floor item that passes the whitelist, else one in a supply point.</summary>
    public bool TryFindLoose(Entity<MobItemUseComponent> ent, EntityWhitelist whitelist, out EntityUid item)
    {
        item = default;
        var own = _transform.GetMapCoordinates(ent);
        var nearest = ent.Comp.SearchRange;
        var found = false;
        _items.Clear();
        _lookup.GetEntitiesInRange(own, ent.Comp.SearchRange, _items, LookupFlags.Uncontained);

        foreach (var candidate in _items)
        {
            var position = _transform.GetMapCoordinates(candidate);
            var distance = (position.Position - own.Position).Length();
            if (distance > nearest
                || _container.IsEntityInContainer(candidate)
                || !IsCandidate(ent, whitelist, candidate)
                || !_senses.CanSee(own, position))
                continue;

            nearest = distance;
            item = candidate;
            found = true;
        }

        return found || SearchSupplies(ent, whitelist, own, out item);
    }

    /// <summary>
    /// Lists every held or worn item that passes the whitelist, with worn items checked two levels deep.
    /// </summary>
    public void GetCarried(Entity<MobItemUseComponent> ent, EntityWhitelist whitelist, List<EntityUid> items)
    {
        foreach (var held in _hands.EnumerateHeld(ent.Owner))
        {
            if (IsCandidate(ent, whitelist, held))
                items.Add(held);
        }

        if (!_inventory.TryGetContainerSlotEnumerator(ent.Owner, out var slots))
            return;

        while (slots.MoveNext(out var slot))
        {
            foreach (var worn in slot.ContainedEntities)
            {
                AddInside(ent, whitelist, worn, SearchDepth, items);
            }
        }
    }

    /// <summary>Adds the entity if it passes, else looks through its containers down to the given depth.</summary>
    private void AddInside(Entity<MobItemUseComponent> ent, EntityWhitelist whitelist, EntityUid uid, int depth,
        List<EntityUid> items)
    {
        if (IsCandidate(ent, whitelist, uid))
        {
            items.Add(uid);
            return;
        }

        if (depth <= 0 || !TryComp<ContainerManagerComponent>(uid, out var manager))
            return;

        foreach (var container in _container.GetAllContainers(uid, manager))
        {
            foreach (var child in container.ContainedEntities)
            {
                AddInside(ent, whitelist, child, depth - 1, items);
            }
        }
    }

    /// <summary>Checks the entity, then its containers down to the given depth.</summary>
    private bool TryFindInside(Entity<MobItemUseComponent> ent, EntityWhitelist whitelist, EntityUid uid, int depth,
        out EntityUid item)
    {
        item = uid;
        if (IsCandidate(ent, whitelist, uid))
            return true;

        if (depth <= 0 || !TryComp<ContainerManagerComponent>(uid, out var manager))
            return false;

        foreach (var container in _container.GetAllContainers(uid, manager))
        {
            foreach (var child in container.ContainedEntities)
            {
                if (TryFindInside(ent, whitelist, child, depth - 1, out item))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Makes the mob skip the item for its reject time.</summary>
    public void Reject(EntityUid uid, EntityUid item, TimeSpan? time = null)
    {
        if (!TryComp<MobItemUseComponent>(uid, out var comp))
            return;

        var now = _timing.CurTime;
        _expiredRejects.Clear();
        foreach (var (rejected, until) in comp.Rejected)
        {
            if (now >= until)
                _expiredRejects.Add(rejected);
        }

        foreach (var rejected in _expiredRejects)
        {
            comp.Rejected.Remove(rejected);
        }

        comp.Rejected[item] = now + (time ?? comp.RejectTime);
    }

    /// <summary>
    /// Notes that the mob set off for an item it doesn't carry. One it keeps setting off for, such as an item it
    /// has no route to, is skipped for a while.
    /// </summary>
    public void NoteSeek(EntityUid uid, EntityUid item)
    {
        if (!TryComp<MobItemUseComponent>(uid, out var comp) || IsCarried(uid, item))
            return;

        if (comp.Seeking != item)
        {
            comp.Seeking = item;
            comp.SeekCount = 0;
        }

        if (++comp.SeekCount < comp.SeekTries)
            return;

        RejectUnreachable(uid, item);
    }

    /// <summary>
    /// Whether the mob carries the item or has a route to it. An item with no route is skipped for a while. A route
    /// found is trusted for the mob's reach check time.
    /// </summary>
    public async Task<bool> CanReach(EntityUid uid, EntityUid item, PathFlags flags, CancellationToken cancelToken)
    {
        if (IsCarried(uid, item) || !TryComp<MobItemUseComponent>(uid, out var comp))
            return true;

        var now = _timing.CurTime;
        var xform = Transform(uid);
        var spot = TakeSpot(item);
        if (comp.Reached == item && now < comp.ReachedUntil
            || _ai.CanMoveInSpace(uid) && spot.EntityId != xform.GridUid)
            return true;

        _ai.Tally(NumobStat.Paths);
        var path = await _pathfinding.GetPath(uid, xform.Coordinates, spot, comp.ReachRange, cancelToken, flags);
        if (cancelToken.IsCancellationRequested || !Exists(uid) || !Exists(item))
            return false;

        if (path.Result != PathResult.Path)
        {
            RejectUnreachable(uid, item);
            return false;
        }

        comp.Reached = item;
        comp.ReachedUntil = now + comp.ReachCheckTime;
        return true;
    }

    /// <summary>Makes the mob skip an item it has no route to, or the supply point holding it, for a while.</summary>
    public void RejectUnreachable(EntityUid uid, EntityUid item)
    {
        if (!TryComp<MobItemUseComponent>(uid, out var comp))
            return;

        if (comp.Seeking == item)
            comp.Seeking = null;

        Reject(uid, TryGetSupplyPoint(item, out var point) ? point : item, comp.SeekRejectTime);
    }

    /// <summary>Ends the count of set-offs for an item the mob now has.</summary>
    public void ClearSeek(EntityUid uid, EntityUid item)
    {
        if (!TryComp<MobItemUseComponent>(uid, out var comp) || comp.Seeking != item)
            return;

        comp.Seeking = null;
        comp.SeekCount = 0;
    }

    /// <summary>True when the item's outermost container belongs to the mob.</summary>
    public bool IsCarried(EntityUid uid, EntityUid item)
    {
        return Exists(item) && _container.TryGetOuterContainer(item, Transform(item), out var container)
            && container.Owner == uid;
    }

    /// <summary>True when no mob's throw cooldown on the target is running.</summary>
    public bool CanThrowAt(EntityUid target)
    {
        return !_thrownAt.TryGetValue(target, out var until) || _timing.CurTime >= until;
    }

    /// <summary>Starts the mob's throw cooldown on the target, clearing expired ones once the list grows.</summary>
    public void MarkThrown(EntityUid uid, EntityUid target)
    {
        if (!TryComp<MobItemUseComponent>(uid, out var comp))
            return;

        var now = _timing.CurTime;
        if (_thrownAt.Count >= SweepAt)
        {
            _expired.Clear();
            foreach (var (key, until) in _thrownAt)
            {
                if (now >= until)
                    _expired.Add(key);
            }

            foreach (var key in _expired)
            {
                _thrownAt.Remove(key);
            }
        }

        _thrownAt[target] = now + comp.ThrowCooldown;
    }

    /// <summary>True when the item passes the whitelist, isn't rejected and no handler cancels it.</summary>
    private bool IsCandidate(Entity<MobItemUseComponent> ent, EntityWhitelist whitelist, EntityUid item)
    {
        if (ent.Comp.Rejected.TryGetValue(item, out var until) && _timing.CurTime < until
            || !_whitelist.IsWhitelistPass(whitelist, item))
            return false;

        var ev = new MobItemCandidateEvent(ent.Owner);
        RaiseLocalEvent(item, ref ev);
        return !ev.Cancelled;
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _thrownAt.Clear();
    }
}

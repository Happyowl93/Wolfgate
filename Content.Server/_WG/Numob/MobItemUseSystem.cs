using System.Linq;
using Content.Server.EntityEffects.EffectConditions;
using Content.Server.EntityEffects.Effects;
using Content.Shared.EntityEffects;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Whitelist;
using Robust.Shared.Containers;
using Content.Shared.Damage;
using Content.Server.Medical.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Atmos.Components;
using Content.Server.Medical;
using Content.Shared._Onyx.Wounds;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Finds items a mob carries or sees that pass a whitelist. Rejects and search holds live in <see cref="MobErrandSystem"/>.</summary>
public sealed partial class MobItemUseSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private HealingSystem _healing = default!;
    [Dependency] private WoundHealingSystem _woundHealing = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobErrandSystem _errands = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly HashSet<Entity<ItemComponent>> _items = new();

    /// <summary>One of each conjured medicine, kept off the map (<see cref="MobItemUseComponent.ConjureTreatment"/>).</summary>
    private readonly Dictionary<EntProtoId, EntityUid> _conjured = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<Content.Shared.GameTicking.RoundRestartCleanupEvent>(_ =>
        {
            _conjured.Clear();
        });

        SubscribeLocalEvent<HyposprayComponent, MobItemCandidateEvent>(OnHyposprayCandidate);
        SubscribeLocalEvent<HealingComponent, MobItemCandidateEvent>(OnHealingCandidate);
        SubscribeLocalEvent<GasTankComponent, MobItemCandidateEvent>(OnGasTankCandidate);
    }

    /// <summary>A tank the mob breathes from or wears in a slot is its air, never a club.</summary>
    private void OnGasTankCandidate(Entity<GasTankComponent> ent, ref MobItemCandidateEvent args)
    {
        if (ent.Comp.IsConnected
            || Transform(ent).ParentUid == args.User && _inventory.TryGetContainingSlot(ent.Owner, out _))
            args.Cancelled = true;
    }

    /// <summary>True when the mob holds or wears an item that passes the whitelist, whether or not it uses items.</summary>
    public bool Carries(EntityUid uid, EntityWhitelist whitelist)
    {
        return Search((uid, CompOrNull<MobItemUseComponent>(uid)), new MobItemQuery(whitelist, MobItemSources.Carried), out _);
    }

    /// <summary>Skips a healing item that would treat nothing the mob has, as burn ointment on a brute wound.</summary>
    private void OnHealingCandidate(Entity<HealingComponent> ent, ref MobItemCandidateEvent args)
    {
        if (TryComp<DamageableComponent>(args.User, out var damageable) && !Treats(ent.Comp, (args.User, damageable)))
            args.Cancelled = true;
    }

    /// <summary>
    /// Whether the item would treat the body: a wound host by the healing system's own wound check, any other body by
    /// its damage container and a damage type the item heals that the body has.
    /// </summary>
    private bool Treats(HealingComponent healing, Entity<DamageableComponent> body)
    {
        if (HasComp<WoundHostComponent>(body))
            return _healing.IsWoundDamaged(body, healing, null);

        if (healing.DamageContainers is { } containers && body.Comp.DamageContainerID is { } container
            && !containers.Contains(container))
            return false;

        foreach (var (type, amount) in healing.Damage.DamageDict)
        {
            if (amount < 0 && body.Comp.Damage.DamageDict.TryGetValue(type, out var has) && has > 0)
                return true;
        }

        return healing.ModifyBloodLevel > 0;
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
            if (!_proto.TryIndex<ReagentPrototype>(reagent.Prototype, out var prototype) || prototype.Metabolisms == null)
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

    /// <summary>True when the item is carried by the mob or lies loose, so taking it robs no one.</summary>
    public bool IsFree(EntityUid uid, EntityUid item)
    {
        return Exists(item) && (!_container.IsEntityInContainer(item) || IsCarried(uid, item));
    }

    /// <summary>
    /// Finds an item that passes the whitelist. A failed search is held back per mob and whitelist for the cooldown,
    /// which it starts unless <paramref name="remember"/> is false.
    /// </summary>
    public bool TryFindItem(
        Entity<MobItemUseComponent> ent,
        EntityWhitelist whitelist,
        bool allowGround,
        out EntityUid item,
        bool remember = true)
    {
        return TryFindItem(ent, new MobItemQuery(whitelist, allowGround ? MobItemSources.All : MobItemSources.Carried), out item, remember);
    }

    /// <summary>Finds an item for the query, held back per mob and whitelist like the whitelist overload.</summary>
    public bool TryFindItem(Entity<MobItemUseComponent> ent, MobItemQuery query, out EntityUid item, bool remember)
    {
        item = default;
        if (!_errands.MayRetry(ent, query.Whitelist))
            return false;

        if (TryFindItem(ent.Owner, query, out item))
            return true;

        if (remember)
            _errands.HoldRetry(ent, query.Whitelist, ent.Comp.Cooldown);

        return false;
    }

    /// <summary>Finds an item for the query, with no retry hold. The floor is only searched with the component.</summary>
    public bool TryFindItem(EntityUid uid, MobItemQuery query, out EntityUid item)
    {
        item = default;
        return TryComp<HandsComponent>(uid, out var hands)
               && hands.Count > 0
               && Search((uid, CompOrNull<MobItemUseComponent>(uid)), query, out item);
    }

    /// <summary>
    /// Checks held items, then worn items two levels deep, then the nearest visible floor item, which needs the
    /// component, each as the query's sources allow.
    /// </summary>
    private bool Search(Entity<MobItemUseComponent?> ent, MobItemQuery query, out EntityUid item)
    {
        if ((query.Sources & MobItemSources.Held) != 0)
        {
            foreach (var held in _hands.EnumerateHeld(ent.Owner))
            {
                if (!IsCandidate(ent, query, held))
                    continue;

                item = held;
                return true;
            }
        }

        if ((query.Sources & MobItemSources.Worn) != 0
            && _inventory.TryGetContainerSlotEnumerator(ent.Owner, out var slots))
        {
            while (slots.MoveNext(out var slot))
            {
                foreach (var worn in slot.ContainedEntities)
                {
                    if (TryFindInside(ent, query, worn, 2, out item))
                        return true;
                }
            }
        }

        item = default;
        if ((query.Sources & MobItemSources.Ground) == 0 || ent.Comp is not { } comp)
            return false;

        var own = _transform.GetMapCoordinates(ent);
        var nearest = comp.SearchRange;
        var found = false;
        _items.Clear();
        _lookup.GetEntitiesInRange(own, comp.SearchRange, _items, LookupFlags.Uncontained);

        foreach (var candidate in _items)
        {
            var position = _transform.GetMapCoordinates(candidate);
            var distance = (position.Position - own.Position).Length();
            if (distance > nearest
                || _container.IsEntityInContainer(candidate)
                || !_errands.Free(ent, candidate)
                || !IsCandidate(ent, query, candidate)
                || !_senses.CanSee(own, position))
                continue;

            nearest = distance;
            item = candidate;
            found = true;
        }

        return found;
    }

    /// <summary>
    /// Checks the entity, then its containers down to the given depth. A gun's own slots are never searched, so a
    /// reload never strips the magazine, chamber or cell out of a holstered backup gun.
    /// </summary>
    private bool TryFindInside(Entity<MobItemUseComponent?> ent, MobItemQuery query, EntityUid uid, int depth, out EntityUid item)
    {
        item = uid;
        if (IsCandidate(ent, query, uid))
            return true;

        if (depth <= 0 || HasComp<GunComponent>(uid) || !TryComp<ContainerManagerComponent>(uid, out var manager))
            return false;

        foreach (var container in _container.GetAllContainers(uid, manager))
        {
            foreach (var child in container.ContainedEntities)
            {
                if (TryFindInside(ent, query, child, depth - 1, out item))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Whether the mob may treat its own wounds now: it treats in a fight and its treat gap has passed.</summary>
    public bool MayTreat(EntityUid uid)
    {
        return TryComp<MobItemUseComponent>(uid, out var comp) && comp.Treats && _timing.CurTime >= comp.NextTreat;
    }

    /// <summary>Whether the mob may treat its own wounds out of a fight now: it does so and its calm gap has passed.</summary>
    public bool MayTreatCalm(EntityUid uid)
    {
        return TryComp<MobItemUseComponent>(uid, out var comp) && comp.TreatsCalm && _timing.CurTime >= comp.NextCalmTreat;
    }

    /// <summary>Starts the mob's treat gap after it treated its own wounds, or its calm gap for a calm treatment.</summary>
    public void Treated(EntityUid uid, bool calm = false)
    {
        if (!TryComp<MobItemUseComponent>(uid, out var comp))
            return;

        if (calm)
            comp.NextCalmTreat = _timing.CurTime + comp.CalmTreatGap;
        else
            comp.NextTreat = _timing.CurTime + comp.TreatGap;
    }

    /// <summary>
    /// The conjure cheat (<see cref="MobItemUseComponent.ConjureTreatment"/>): treats the mob's wounds with the first
    /// conjured medicine that helps, and starts its calm gap. False when none helped.
    /// </summary>
    public bool ConjureTreatment(EntityUid uid)
    {
        if (!TryComp<MobItemUseComponent>(uid, out var comp) || !TryComp<DamageableComponent>(uid, out var damageable))
            return false;

        Treated(uid, calm: true);
        foreach (var id in comp.ConjureTreatment)
        {
            if (!_conjured.TryGetValue(id, out var supply) || TerminatingOrDeleted(supply))
                _conjured[id] = supply = Spawn(id, MapCoordinates.Nullspace);

            if (!TryComp<HealingComponent>(supply, out var healing) || !_healing.IsWoundDamaged((uid, damageable), healing, null))
                continue;

            _woundHealing.TryApplyHealing(uid, null, (supply, healing), uid, out _, out _);
            return true;
        }

        return false;
    }

    /// <summary>Makes the mob skip the item for its reject time.</summary>
    public void Reject(EntityUid uid, EntityUid item)
    {
        if (TryComp<MobItemUseComponent>(uid, out var comp))
            _errands.Reject(uid, item, comp.RejectTime);
    }

    /// <summary>Whether the item sits in a gun's own slot, such as a magazine loaded in it.</summary>
    public bool InGun(EntityUid item)
    {
        return _container.TryGetContainingContainer((item, null, null), out var container)
               && HasComp<GunComponent>(container.Owner);
    }

    /// <summary>True when the item's outermost container belongs to the mob.</summary>
    public bool IsCarried(EntityUid uid, EntityUid item)
    {
        return Exists(item) && _container.TryGetOuterContainer(item, Transform(item), out var container) && container.Owner == uid;
    }

    /// <summary>
    /// True when the item passes the whitelist and the mob isn't leaving it alone, and with <see cref="MobItemQuery.CheckUse"/>, is
    /// strong enough and no handler cancels it.
    /// </summary>
    private bool IsCandidate(Entity<MobItemUseComponent?> ent, MobItemQuery query, EntityUid item)
    {
        if (_errands.RejectedFor(ent, item) || !_whitelist.IsWhitelistPass(query.Whitelist, item) || InGun(item))
            return false;

        if (!query.CheckUse)
            return true;

        if (query.MinMeleeDamage > 0f
            && TryComp<MeleeWeaponComponent>(item, out var melee)
            && (HasComp<GunComponent>(item) || melee.Damage.GetTotal().Float() < query.MinMeleeDamage))
            return false;

        var ev = new MobItemCandidateEvent(ent.Owner, query);
        RaiseLocalEvent(item, ref ev);
        return !ev.Cancelled;
    }
}

/// <summary>What an item search looks for and where.</summary>
/// <param name="MinMeleeDamage">Above zero, skips any gun and any melee weapon with less total damage.</param>
/// <param name="CheckUse">Skips items that would not do for their use, such as an empty hypospray or a weak weapon.</param>
/// <param name="MinRounds">Skips any magazine or ammo box holding this many rounds or fewer.</param>
/// <param name="AmmoFor">Set when looking for an ammo box: skips any whose rounds don't fit this magazine whitelist.</param>
public readonly record struct MobItemQuery(
    EntityWhitelist Whitelist,
    MobItemSources Sources = MobItemSources.All,
    float MinMeleeDamage = 0f,
    bool CheckUse = true,
    int MinRounds = 0,
    EntityWhitelist? AmmoFor = null);

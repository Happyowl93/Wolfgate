using Content.Server.Medical.Components;
using Content.Server.Nutrition.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.VendingMachines;
using Content.Shared.Nutrition.Components;
using Content.Shared.VendingMachines;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;

/// <summary>What a mob buys from a vending machine.</summary>
public enum MobVendKind : byte
{
    /// <summary>Food that needs no utensil.</summary>
    Snack,
    Drink,

    /// <summary>Something that heals, from a medical store.</summary>
    Medicine,
}

/// <summary>Find a working vending machine and pick an item in stock.</summary>
[NumobRequires]
public sealed partial class MobFindVendorOperator : MobFindOperator
{
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;
    private VendingMachineSystem _vending = default!;

    private readonly List<string> _items = new();

    [DataField]
    public MobVendKind Sells = MobVendKind.Snack;

    /// <summary>Blackboard key the prototype of the item to buy goes in.</summary>
    [DataField]
    public string ItemKey = NumobBlackboard.VendItem;

    public MobFindVendorOperator()
    {
        Key = NumobBlackboard.Vendor;
        CoordinatesKey = NumobBlackboard.VendorCoordinates;
    }

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _vending = sysManager.GetEntitySystem<VendingMachineSystem>();
    }

    protected override IEnumerable<EntityUid> Candidates(EntityUid owner, TransformComponent xform, MapCoordinates origin)
    {
        return InRange<VendingMachineComponent>(origin, MobFindPlacement.Anchored);
    }

    protected override bool Accept(EntityUid owner, EntityUid candidate, TransformComponent xform)
    {
        // As TryEjectVendorItem refuses a machine that is ejecting, broken or unpowered.
        return xform.Anchored && EntManager.TryGetComponent<VendingMachineComponent>(candidate, out var vending)
            && !vending.Broken && _vending.IsPowered(candidate, EntManager) && Stock(candidate, vending);
    }

    protected override void AddEffects(EntityUid owner, EntityUid found, Dictionary<string, object> effects)
    {
        if (EntManager.TryGetComponent<VendingMachineComponent>(found, out var vending) && Stock(found, vending))
            effects[ItemKey] = _random.Pick(_items);
    }

    /// <summary>Fills the list with what the machine sells of the kind; false when it sells none.</summary>
    private bool Stock(EntityUid machine, VendingMachineComponent vending)
    {
        _items.Clear();
        foreach (var entry in _vending.GetAvailableInventory(machine, vending))
        {
            if (entry.Type == InventoryType.Regular && Sold(entry.ID))
                _items.Add(entry.ID);
        }

        return _items.Count > 0;
    }

    private bool Sold(string id)
    {
        if (!_prototypes.TryIndex<EntityPrototype>(id, out var proto))
            return false;

        return Sells switch
        {
            MobVendKind.Snack => proto.TryGetComponent<FoodComponent>(out var food, _factory) && !food.UtensilRequired,
            MobVendKind.Drink => proto.TryGetComponent<DrinkComponent>(out _, _factory),
            MobVendKind.Medicine => proto.TryGetComponent<HealingComponent>(out _, _factory),
            _ => false,
        };
    }
}

using System.Linq;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.LimbTargeting;
using Content.Shared._WG.Modsuits.Components;
using Content.Shared._WG.Wolfmed.Body;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.BodyRig;

// What the shape of a body comes to in play. A large body is hit in a larger circle and weighs more, and a large limb
// takes more before it comes off; but all its limbs together take no more than a human's, so none is a better tank.
public sealed partial class BodyRigSystem
{
    [Dependency] private CharacterSize.CharacterSizeSystem _sizes = default!;
    [Dependency] private BodyRigShapeSystem _shape = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedStorageSystem _storage = default!;

    private void InitializeShape()
    {
        SubscribeLocalEvent<BodyRigShapeComponent, StartingGearEquippedEvent>(OnStartingGear);
    }

    /// <summary>Gives a body just fitted the shape its art has.</summary>
    private void FitShape(Entity<BodyRigLimbsComponent> ent, BodyRigData rig)
    {
        var shape = EnsureComp<BodyRigShapeComponent>(ent);
        shape.Closed = BodyRigSize.ClosedSlots(rig);
        Dirty(ent, shape);

        _sizes.Fit(ent, rig);
        EmptyClosed((ent, shape));
    }

    /// <summary>
    /// How much a limb takes, to one of its kind that is a human's size. Where all of them together would take more than
    /// a human's, each takes less for it.
    /// </summary>
    public float Toughness(BodyRigData rig, int index)
    {
        if (!_cfg.GetCVar(BodyRigCVars.ShapeStats))
            return 1f;

        return BodyRigSize.Toughness(rig.Parts[index]) * _shape.LimbShare(rig);
    }

    /// <summary>Makes a limb as tough as its size says and as easily aimed at, and protected by what it is drawn in.</summary>
    private void Toughen(EntityUid limb, WGLimbComponent comp, BodyRigData rig, int index)
    {
        var part = rig.Parts[index];
        EnsureComp<BodyRigWearsComponent>(limb).Armor = Enumerable.Range(0, part.Wears.Length)
            .Select(slot => BodyRigSize.Protects(part, slot))
            .ToArray();
        if (part.Kind is BodyRigKind.Torso or BodyRigKind.Head)
            return;

        comp.Aim = _cfg.GetCVar(BodyRigCVars.ShapeStats) ? MathF.Sqrt(BodyRigSize.Toughness(part)) : 1f;
        SetToughness(limb, Toughness(rig, index));
    }

    private void SetToughness(EntityUid limb, float toughness)
    {
        if (MetaData(limb).EntityPrototype is not { } proto
            || !proto.TryComp(out WolfmedBodyPartComponent? stock, EntityManager.ComponentFactory)
            || !TryComp<WolfmedBodyPartComponent>(limb, out var part))
        {
            return;
        }

        part.MaxDamage = stock.MaxDamage * toughness;
        part.AmputationThresholds = Scale(stock.AmputationThresholds, toughness);
        part.DismembermentFinishingDamage = Scale(stock.DismembermentFinishingDamage, toughness);
    }

    private static Dictionary<ProtoId<DamageTypePrototype>, FixedPoint2> Scale(
        Dictionary<ProtoId<DamageTypePrototype>, FixedPoint2> damage,
        float by)
    {
        return damage.ToDictionary(pair => pair.Key, pair => pair.Value * by);
    }

    private void OnStartingGear(Entity<BodyRigShapeComponent> ent, ref StartingGearEquippedEvent args)
    {
        EmptyClosed(ent);
    }

    /// <summary>
    /// Takes off what a body was dressed in without asking and can't wear: into its bags if it fits there, else into its
    /// hands. What is part of a suit stays, as that seals around whatever is in it.
    /// </summary>
    private void EmptyClosed(Entity<BodyRigShapeComponent> ent)
    {
        if (!TryComp<BodyComponent>(ent, out var body))
            return;

        var closed = ent.Comp.Closed;
        if (_body.WgHolders((ent, body)).Count == 0)
            closed |= SlotFlags.GLOVES;

        if (_body.WgCarriers((ent, body)).Count == 0)
            closed |= SlotFlags.FEET;

        if (closed == SlotFlags.NONE || !_inventory.TryGetContainerSlotEnumerator(ent.Owner, out var slots, closed))
            return;

        while (slots.NextItem(out var item, out var slot))
        {
            if (HasComp<AttachedClothingComponent>(item)
                || HasComp<ModPartComponent>(item)
                || !_inventory.TryUnequip(ent, slot.Name, silent: true, force: true))
            {
                continue;
            }

            if (!PutInBag(ent, item))
                _hands.PickupOrDrop(ent, item, checkActionBlocker: false, animate: false);
        }
    }

    private bool PutInBag(EntityUid uid, EntityUid item)
    {
        var slots = _inventory.GetSlotEnumerator(uid);
        while (slots.NextItem(out var worn))
        {
            if (TryComp<StorageComponent>(worn, out var storage)
                && _storage.Insert(worn, item, out _, storageComp: storage, playSound: false))
            {
                return true;
            }
        }

        return false;
    }
}

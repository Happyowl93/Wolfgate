using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Clothing.Components;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// The crew's side of numob's EVA (<see cref="MobEvaSystem"/>, which puts any mob on internals in bad air and walks it
/// to safe air, a spare tank or an air supply): void kits for posts with no air, a low tank that drops a job in bad air
/// or sends a crewman with a job to a spare, and which air supplies are the crew's and who keeps his post instead.
/// Runs on numob's air check (<see cref="MobEvaCheckEvent"/>).
/// </summary>
public sealed partial class WGCrewEvaSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private MobEvaSystem _mobEva = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewComponent, MobEvaCheckEvent>(OnEvaCheck);
        SubscribeLocalEvent<WGCrewComponent, MobEvaRefillAttemptEvent>(OnRefillAttempt);
        SubscribeLocalEvent<WGCrewComponent, MobEvaSourceEvent>(OnSource);
    }

    /// <summary>The slots of a void kit, in the order they have to go on: the tank hangs off the suit.</summary>
    private static readonly string[] VoidKitSlots = { "outerClothing", "head", "mask", "suitstorage" };

    /// <summary>
    /// Dresses a crewman for a post with no air: a pressure suit, helmet, mask and a tank that is kept full for as
    /// long as he wears it. What his loadout had in those slots is replaced.
    /// </summary>
    public void GiveVoidKit(EntityUid mob)
    {
        var kit = EnsureComp<WGCrewVoidKitComponent>(mob);
        // Dressed even when immune: the kit is what he is seen to wear for vacuum.
        if (!_mobEva.Ready((mob, EnsureComp<MobEvaComponent>(mob))) && _prototypes.TryIndex(kit.Gear, out var gear))
        {
            var coordinates = Transform(mob).Coordinates;
            foreach (var slot in VoidKitSlots)
            {
                if (!gear.Equipment.TryGetValue(slot, out var proto))
                    continue;
                if (_inventory.TryGetSlotEntity(mob, slot, out var old) && _inventory.TryUnequip(mob, slot, silent: true, force: true))
                    QueueDel(old);
                var item = Spawn(proto, coordinates);
                if (!_inventory.TryEquip(mob, item, slot, silent: true, force: true))
                    QueueDel(item);
            }
            FitSuitHelmet(mob);
        }
        TopUp(mob, kit);
        Prepare(mob);
    }

    /// <summary>
    /// Puts the worn suit's own helmet on, in place of a loose suit helmet or on a bare head. Gear names the helmet on
    /// its own, but a suit helmet is no item: knocked off with the head, it lay on the floor and couldn't be picked up.
    /// </summary>
    public void FitSuitHelmet(EntityUid mob)
    {
        _inventory.TryGetSlotEntity(mob, "head", out var loose);
        if (loose != null && (HasComp<ItemComponent>(loose) || HasComp<AttachedClothingComponent>(loose))
            || !_inventory.TryGetSlotEntity(mob, "outerClothing", out var suit)
            || !TryComp<ToggleableClothingComponent>(suit, out var toggleable))
            return;

        var container = toggleable.Container;
        var pieces = toggleable.ClothingUids;
        if (container == null)
            return;

        foreach (var (piece, slot) in pieces)
        {
            if (slot != "head" || !container.Contains(piece))
                continue;
            if (loose != null)
            {
                if (!_inventory.TryUnequip(mob, "head", silent: true, force: true))
                    return;
                QueueDel(loose);
            }
            _inventory.TryEquip(mob, piece, "head", silent: true, force: true);
            return;
        }
    }

    /// <summary>
    /// Refills what a void kit's tank has lost with the gas its wearer breathes; a tank of anything else is emptied
    /// first, as the kit's tank is always his own air.
    /// </summary>
    private void TopUp(EntityUid mob, WGCrewVoidKitComponent kit)
    {
        if (!_inventory.TryGetSlotEntity(mob, "suitstorage", out var tank) || !TryComp<GasTankComponent>(tank, out var gas))
            return;
        var air = gas.Air;
        var breath = _mobEva.Breath(mob);
        if (air.Volume <= 0f)
            return;
        if (air.TotalMoles > 0f && !MobEvaSystem.IsBreathable(breath, air, Atmospherics.OneAtmosphere))
            air.Clear();
        if (air.Pressure >= kit.TankPressure * 0.9f)
            return;
        if (air.TotalMoles <= 0f)
            air.Temperature = Atmospherics.T20C;
        var missing = (kit.TankPressure - air.Pressure) * air.Volume / (Atmospherics.R * air.Temperature);
        air.AdjustMoles(BreathGas(breath), missing);
    }

    /// <summary>The first gas the body breathes, oxygen for a body that names none.</summary>
    private static Gas BreathGas(MobBreath breath)
    {
        for (var gas = 0; gas < Atmospherics.TotalNumberOfGases; gas++)
        {
            if (breath.BreathesGas(gas))
                return (Gas) gas;
        }

        return Gas.Oxygen;
    }

    /// <summary>Whether a crewman can work in bad air: immune to it, or ready on internals (numob's EVA, which he gets if he lacks it).</summary>
    public bool Prepare(EntityUid mob) => _mobEva.Prepare(mob, ensure: true);

    /// <summary>
    /// Before numob sees to his internals: a void kit's tank is kept full, a crewman who suits up when the air goes bad
    /// dresses, a low tank in bad air drops his job, and a low tank before a job sends him to a spare.
    /// </summary>
    private void OnEvaCheck(Entity<WGCrewComponent> ent, ref MobEvaCheckEvent args)
    {
        var uid = ent.Owner;
        if (TryComp<WGCrewVoidKitComponent>(uid, out var kit))
            TopUp(uid, kit);
        // The air itself: an immune crewman who suits up still dresses when it goes bad.
        if (!args.Breathable && HasComp<WGCrewSuitUpComponent>(uid) && !HasComp<WGCrewVoidKitComponent>(uid))
            GiveVoidKit(uid);
        if (!TryComp<MobEvaComponent>(uid, out var eva) || !_mobEva.LowTank((uid, eva)))
            return;

        var work = EntityManager.System<WGCrewWorkSystem>();
        // Only a worker in bad air drops his job; in breathable air the work system ends one that needs the suit.
        if (!args.Breathable)
        {
            if (!_mobEva.Ready((uid, eva)))
                work.CancelWorker(uid);
        }
        else if (work.HasJob(uid) && !_mobEva.Refilling(uid))
            _mobEva.SeekSpare(uid);
    }

    /// <summary>Pilots and gunners keep their consoles rather than walk to fill a tank.</summary>
    private void OnRefillAttempt(Entity<WGCrewComponent> ent, ref MobEvaRefillAttemptEvent args)
    {
        if (ent.Comp.Duty is WGCrewDuties.Pilot or WGCrewDuties.Gunnery)
            args.Cancelled = true;
    }

    /// <summary>A crewman fills his tank only from his own ship's air supplies.</summary>
    private void OnSource(Entity<WGCrewComponent> ent, ref MobEvaSourceEvent args)
    {
        if (args.Stage == MobEvaStage.Refill && ent.Comp.Post?.EntityId is { } home && Transform(args.Source).GridUid != home)
            args.Cancelled = true;
    }
}

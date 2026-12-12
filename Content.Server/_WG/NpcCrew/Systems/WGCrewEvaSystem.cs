using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Clothing.Components;
using Content.Shared.Inventory;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// The crew's side of numob's EVA (<see cref="MobEvaSystem"/>, which puts any mob on internals in bad air): void kits
/// for posts with no air, a low tank that drops a job and sends him to safe air or a spare, and refills at a canister.
/// Runs on numob's air check (<see cref="MobEvaCheckEvent"/>).
/// </summary>
public sealed partial class WGCrewEvaSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedGasTankSystem _tanks = default!;
    [Dependency] private SharedInternalsSystem _internals = default!;
    [Dependency] private WGCrewPlannerSystem _planner = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private MobEvaSystem _mobEva = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;

    private readonly HashSet<Entity<GasTankComponent>> _spareTanks = new();
    private readonly Dictionary<EntityUid, EntityCoordinates> _safetyDestinations = new();
    private readonly Dictionary<EntityUid, (TimeSpan Until, EntityUid Grid, bool Safe)> _safetyChecked = new();
    private readonly Dictionary<EntityUid, (EntityUid Canister, TimeSpan Until)> _refills = new();
    private readonly Dictionary<EntityUid, TimeSpan> _nextRefillSearch = new();
    private readonly List<EntityUid> _stale = new();

    /// <summary>Below this an idle crewman in safe air goes to fill his tank.</summary>
    private const float RefillBelow = 600;

    /// <summary>What a tank is filled to at a canister: ten atmospheres, as a filled tank comes.</summary>
    private const float RefillPressure = 10 * Content.Shared.Atmos.Atmospherics.OneAtmosphere;

    /// <summary>Other gases, in kPa, above which a canister's spot counts as foul.</summary>
    private const float FoulAir = 1f;

    private static readonly TimeSpan RefillTime = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan RefillSearchBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SafetyCacheTime = TimeSpan.FromSeconds(15);
    private TimeSpan _nextPrune;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewComponent, MobEvaCheckEvent>(OnEvaCheck);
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

    /// <summary>Refills the oxygen a void kit's tank has lost.</summary>
    private void TopUp(EntityUid mob, WGCrewVoidKitComponent kit)
    {
        if (!_inventory.TryGetSlotEntity(mob, "suitstorage", out var tank) || !TryComp<GasTankComponent>(tank, out var gas))
            return;
        var air = gas.Air;
        if (air.Volume <= 0f || air.Pressure >= kit.TankPressure * 0.9f)
            return;
        if (air.TotalMoles <= 0f)
            air.Temperature = Content.Shared.Atmos.Atmospherics.T20C;
        var missing = (kit.TankPressure - air.Pressure) * air.Volume / (Content.Shared.Atmos.Atmospherics.R * air.Temperature);
        air.AdjustMoles(Content.Shared.Atmos.Gas.Oxygen, missing);
    }

    /// <summary>Whether a crewman can work in bad air: immune to it, or ready on internals (numob's EVA).</summary>
    public bool Prepare(EntityUid mob)
    {
        if (_mobEva.IsImmune(mob))
            return true;
        if (!_mobEva.Ready((mob, EnsureComp<MobEvaComponent>(mob))))
            return false;

        // Ready for bad air, he needs no way to safe air.
        _safetyDestinations.Remove(mob);
        return true;
    }

    /// <summary>Low-air crew walk to safe air or a replacement tank through the normal crew work branch.</summary>
    public bool TryGetSafetyDestination(EntityUid mob, out EntityCoordinates coordinates)
    {
        if (!_safetyDestinations.TryGetValue(mob, out coordinates))
            return false;
        if (coordinates.IsValid(EntityManager) && !TerminatingOrDeleted(coordinates.EntityId))
            return true;
        _safetyDestinations.Remove(mob);
        coordinates = default;
        return false;
    }

    /// <summary>Sends a crewman refused work for want of air to the nearest usable spare tank, if there is one.</summary>
    public void SeekSpare(EntityUid mob)
    {
        // On his way to a canister already: that walk stands.
        if (_refills.ContainsKey(mob))
            return;
        if (TryComp<WGCrewComponent>(mob, out var crew))
            FindSafety(mob, crew, true);
    }

    /// <summary>A loose tank worth swapping to. See <see cref="MobEvaSystem.IsUsableSpare"/>.</summary>
    public bool IsUsableSpare(EntityUid uid, GasTankComponent gas) => _mobEva.IsUsableSpare(uid, gas);

    private void FindSafety(EntityUid mob, WGCrewComponent crew, bool safe)
    {
        var grid = crew.Post?.EntityId ?? Transform(mob).GridUid;
        if (grid is not { } home || TerminatingOrDeleted(home) || !TryComp<MapGridComponent>(home, out var map))
        {
            _safetyDestinations.Remove(mob);
            _safetyChecked.Remove(mob);
            return;
        }
        var now = _timing.CurTime;
        if (_safetyChecked.TryGetValue(mob, out var last) && last.Grid == home && last.Safe == safe && now < last.Until)
            return;
        _safetyChecked[mob] = (now + SafetyCacheTime, home, safe);
        EntityCoordinates? best = null;
        var distance = float.MaxValue;
        var here = _transform.GetWorldPosition(mob);
        if (!safe)
        {
            var tiles = _maps.GetAllTiles(home, map);
            while (tiles.MoveNext(out var tile))
            {
                if (!_planner.IsSafePost(home, tile.Value.GridIndices, map))
                    continue;
                var point = _maps.GridTileToLocal(home, map, tile.Value.GridIndices);
                var squared = (_transform.ToWorldPosition(point) - here).LengthSquared();
                if (squared < distance) { best = point; distance = squared; }
            }
        }
        else
        {
            // Loose tanks on the grid only, not every wall and cable of it.
            _spareTanks.Clear();
            _lookup.GetLocalEntitiesIntersecting(home, map.LocalAABB, _spareTanks, LookupFlags.Uncontained);
            foreach (var (child, gas) in _spareTanks)
            {
                if (!IsUsableSpare(child, gas))
                    continue;
                var xform = Transform(child);
                if (!_planner.IsSafePost(home, _maps.TileIndicesFor(home, map, xform.Coordinates), map))
                    continue;
                var squared = (_transform.GetWorldPosition(xform) - here).LengthSquared();
                if (squared < distance) { best = xform.Coordinates; distance = squared; }
            }
        }
        if (best is { } destination)
            _safetyDestinations[mob] = destination;
        else
            _safetyDestinations.Remove(mob);
    }

    /// <summary>
    /// Before numob sees to his internals: a void kit's tank is kept full, a crewman who suits up when the air goes bad
    /// dresses, a low tank in bad air or before a job drops the job and sends him to safe air or a spare, and in safe
    /// air a run-down tank goes to a canister when he is idle.
    /// </summary>
    private void OnEvaCheck(Entity<WGCrewComponent> ent, ref MobEvaCheckEvent args)
    {
        var (uid, crew) = ent;
        var now = _timing.CurTime;
        if (now >= _nextPrune)
        {
            _nextPrune = now + TimeSpan.FromSeconds(1);
            Prune(now);
        }

        if (TryComp<WGCrewVoidKitComponent>(uid, out var kit))
            TopUp(uid, kit);
        // The air itself: an immune crewman who suits up still dresses when it goes bad.
        var safe = args.Breathable;
        if (!safe && HasComp<WGCrewSuitUpComponent>(uid) && !HasComp<WGCrewVoidKitComponent>(uid))
            GiveVoidKit(uid);
        if (!TryComp<MobEvaComponent>(uid, out var eva))
            return;

        var work = EntityManager.System<WGCrewWorkSystem>();
        var low = _mobEva.LowTank((uid, eva));
        var seeking = _safetyDestinations.ContainsKey(uid);
        // Bad air ends a refill first, so the safety search below keeps the destination it stores.
        if (!safe)
            EndRefill(uid);
        var refilling = _refills.ContainsKey(uid);
        // A pilot or gunner in breathable air keeps the post; only crew in bad air or about to work need a good tank.
        if (low && (!safe || seeking && !refilling || work.HasJob(uid)))
        {
            if (!_mobEva.Ready((uid, eva)))
            {
                // Only a worker in bad air drops his job; in breathable air the work system ends one that needs the suit.
                if (!safe)
                    work.CancelWorker(uid);

                FindSafety(uid, crew, safe);
                if (!safe && _inventory.TryGetSlotEntity(uid, eva.TankSlot, out var wornTank)
                    && TryComp<GasTankComponent>(wornTank, out var connectable) && !connectable.IsConnected)
                    _tanks.ConnectToInternals((wornTank.Value, connectable), uid);
            }
            else
                _safetyDestinations.Remove(uid);
        }
        else if (!low && seeking && !refilling)
            _safetyDestinations.Remove(uid);

        if (safe && !_mobEva.IsImmune(uid))
            UpdateRefill(uid, crew, Transform(uid), work.HasJob(uid));
    }

    /// <summary>The tank a crewman breathes from: the connected one, else the one internals would pick.</summary>
    private Entity<GasTankComponent>? BreathingTank(EntityUid mob)
    {
        if (TryComp<InternalsComponent>(mob, out var internals) && internals.GasTankEntity is { } connected
            && TryComp<GasTankComponent>(connected, out var gas))
            return (connected, gas);
        return _internals.FindBestGasTank(mob);
    }

    /// <summary>
    /// An idle crewman in safe air whose tank has run down walks to a canister of breathable gas on his ship and fills
    /// it there from the canister's own air. Pilots and gunners keep their consoles; nothing is made from nothing.
    /// </summary>
    private void UpdateRefill(EntityUid mob, WGCrewComponent crew, TransformComponent xform, bool working)
    {
        var now = _timing.CurTime;
        if (_refills.TryGetValue(mob, out var refill))
        {
            if (now >= refill.Until || TerminatingOrDeleted(refill.Canister)
                || !TryComp<GasCanisterComponent>(refill.Canister, out var canister) || BreathingTank(mob) is not { } tank)
            {
                EndRefill(mob);
                return;
            }
            if (!_interaction.InRangeUnobstructed(mob, refill.Canister))
                return;
            // Its air may have changed since he chose it (a pipe net merged in): only breathable gas goes in his tank.
            if (IsRefillSource(canister.Air))
                Fill(tank, canister.Air);
            EndRefill(mob);
            _nextRefillSearch[mob] = now + RefillSearchBackoff;
            return;
        }

        if (working || crew.Duty is WGCrewDuties.Pilot or WGCrewDuties.Gunnery
            || _nextRefillSearch.TryGetValue(mob, out var next) && now < next)
            return;
        _nextRefillSearch[mob] = now + RefillSearchBackoff;
        if (BreathingTank(mob) is not { } low || low.Comp.Air.Pressure >= RefillBelow
            || crew.Post?.EntityId is not { } home || xform.GridUid != home || !TryComp<MapGridComponent>(home, out var map))
            return;

        EntityUid? best = null;
        var distance = float.MaxValue;
        var here = _transform.GetWorldPosition(xform);
        var canisters = EntityQueryEnumerator<GasCanisterComponent, TransformComponent>();
        while (canisters.MoveNext(out var candidate, out var canister, out var canisterXform))
        {
            if (canisterXform.GridUid != home || !IsRefillSource(canister.Air)
                || !_planner.HasBreathableAir(home, _maps.TileIndicesFor(home, map, canisterXform.Coordinates), FoulAir))
                continue;
            var squared = (_transform.GetWorldPosition(canisterXform) - here).LengthSquared();
            if (squared < distance)
            {
                best = candidate;
                distance = squared;
            }
        }
        if (best is not { } source)
            return;
        _refills[mob] = (source, now + RefillTime);
        _safetyDestinations[mob] = Transform(source).Coordinates;
    }

    /// <summary>A canister worth filling from: breathable at regulator pressure, with plenty left to spare.</summary>
    private static bool IsRefillSource(Content.Shared.Atmos.GasMixture air)
    {
        return air.Pressure > RefillPressure * 1.5f
            && MobEvaSystem.IsBreathable(air, Content.Shared.Atmos.Atmospherics.OneAtmosphere);
    }

    /// <summary>Moves gas from a canister into a tank until the tank reaches <see cref="RefillPressure"/>.</summary>
    private void Fill(Entity<GasTankComponent> tank, Content.Shared.Atmos.GasMixture source)
    {
        var air = tank.Comp.Air;
        if (air.Volume <= 0f || source.Temperature <= 0f || air.Pressure >= RefillPressure)
            return;
        var moles = (RefillPressure - air.Pressure) * air.Volume / (Content.Shared.Atmos.Atmospherics.R * source.Temperature);
        _atmos.Merge(air, source.Remove(moles));
    }

    private void EndRefill(EntityUid mob)
    {
        if (_refills.Remove(mob))
            _safetyDestinations.Remove(mob);
    }

    /// <summary>Drops bookkeeping for deleted crew and elapsed timers.</summary>
    private void Prune(TimeSpan now)
    {
        _stale.Clear();
        foreach (var (uid, coordinates) in _safetyDestinations)
        {
            if (TerminatingOrDeleted(uid) || !coordinates.IsValid(EntityManager) || TerminatingOrDeleted(coordinates.EntityId))
                _stale.Add(uid);
        }
        foreach (var uid in _stale)
            _safetyDestinations.Remove(uid);

        _stale.Clear();
        foreach (var (uid, entry) in _safetyChecked)
        {
            if (now >= entry.Until || TerminatingOrDeleted(uid) || TerminatingOrDeleted(entry.Grid))
                _stale.Add(uid);
        }
        foreach (var uid in _stale)
            _safetyChecked.Remove(uid);

        _stale.Clear();
        foreach (var (uid, next) in _nextRefillSearch)
        {
            if (now >= next || TerminatingOrDeleted(uid))
                _stale.Add(uid);
        }
        foreach (var uid in _stale)
            _nextRefillSearch.Remove(uid);

        _stale.Clear();
        foreach (var (uid, refill) in _refills)
        {
            if (TerminatingOrDeleted(uid) || TerminatingOrDeleted(refill.Canister))
                _stale.Add(uid);
        }
        foreach (var uid in _stale)
            EndRefill(uid);
    }
}

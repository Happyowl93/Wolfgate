using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._Shitmed.Body.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>
/// EVA for any mob with <see cref="MobEvaComponent"/>: in bad air it gets on internals, in good air it comes off them.
/// Mobs check on their own schedule, an asleep one less often, as its lungs work either way: crew kitted for vacuum
/// sleep through a breach (<c>WGCrewSleepSystem</c>) and rely on this to go on internals.
/// </summary>
public sealed class MobEvaSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedGasTankSystem _tanks = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedInternalsSystem _internals = default!;
    [Dependency] private SharedMapSystem _maps = default!;

    /// <summary>The least oxygen, in kPa, that air needs to be breathable.</summary>
    private const float MinOxygen = 16f;

    /// <summary>An asleep mob checks its air this many times less often.</summary>
    private const int AsleepSlowdown = 4;

    /// <summary>How far a mob looks for a loose spare tank.</summary>
    private const float SpareSearchRange = 8f;

    private readonly HashSet<Entity<GasTankComponent>> _spares = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MobEvaComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var eva, out var xform))
        {
            if (now < eva.NextCheck)
                continue;

            var interval = HasComp<ActiveNPCComponent>(uid) ? eva.Interval : eva.Interval * AsleepSlowdown;
            eva.NextCheck = now + interval * _random.NextFloat(0.9f, 1.1f);
            if (!_mobs.IsAlive(uid) || HasComp<ActorComponent>(uid))
                continue;

            Check((uid, eva), xform, now);
        }
    }

    private void Check(Entity<MobEvaComponent> ent, TransformComponent xform, TimeSpan now)
    {
        var uid = ent.Owner;
        var internals = CompOrNull<InternalsComponent>(uid);
        // Other gases must fall further before internals come off than it takes to put them on, so they don't flicker.
        var limit = internals?.GasTankEntity != null ? ent.Comp.CleanAir : ent.Comp.FoulAir;
        var breathable = InBreathableAir(xform, limit);
        var safe = breathable || IsImmune(uid);
        var ev = new MobEvaCheckEvent(safe, breathable);
        RaiseLocalEvent(uid, ref ev);

        if (!safe)
        {
            if (!Ready(ent))
                ConnectAnyTank(uid, internals);
            return;
        }

        // Through the tank, so the tank and the internals agree: one still in its connect delay keeps them on until
        // the next check.
        if (internals is { GasTankEntity: { } feeding } && TryComp<GasTankComponent>(feeding, out var gas)
            && now >= ent.Comp.PreparedUntil)
            _tanks.DisconnectFromInternals((feeding, gas), uid);
    }

    /// <summary>Whether a mob neither needs pressure nor breathes, so bad air cannot hurt it.</summary>
    public bool IsImmune(EntityUid mob)
    {
        return HasComp<PressureImmunityComponent>(mob) && HasComp<BreathingImmunityComponent>(mob);
    }

    /// <summary>Whether a mob can stand in bad air: immune to it, or ready on internals (<see cref="Ready"/>).</summary>
    public bool Prepare(EntityUid mob)
    {
        return IsImmune(mob) || TryComp<MobEvaComponent>(mob, out var eva) && Ready((mob, eva));
    }

    /// <summary>
    /// Whether the mob wears a pressure suit and helmet and breathes from a charged suit tank, connecting the tank if
    /// it must; a run-down tank is first swapped for a spare in reach. Ready keeps internals on a while in good air.
    /// </summary>
    public bool Ready(Entity<MobEvaComponent> ent)
    {
        var mob = ent.Owner;
        TryReplaceLowTank(ent);
        if (!Sealed(mob, "outerClothing") || !Sealed(mob, "head")
            || !_inventory.TryGetSlotEntity(mob, ent.Comp.TankSlot, out var tank)
            || !TryComp<GasTankComponent>(tank, out var gas) || gas.Air.Pressure <= ent.Comp.ReservePressure
            || gas.Air.GetMoles(Gas.Oxygen) <= 0)
            return false;

        if (!gas.IsConnected)
            _tanks.ConnectToInternals((tank.Value, gas), mob);
        if (!_internals.AreInternalsWorking(mob))
            return false;

        ent.Comp.PreparedUntil = _timing.CurTime + ent.Comp.KeepOn;
        return true;
    }

    /// <summary>Whether the suit tank is run down, for a mob that is not immune.</summary>
    public bool LowTank(Entity<MobEvaComponent> ent)
    {
        return !IsImmune(ent) && _inventory.TryGetSlotEntity(ent, ent.Comp.TankSlot, out var tank)
               && TryComp<GasTankComponent>(tank, out var gas) && gas.Air.Pressure <= ent.Comp.ReservePressure;
    }

    /// <summary>Whether the item in the slot keeps out vacuum.</summary>
    private bool Sealed(EntityUid mob, string slot)
    {
        return _inventory.TryGetSlotEntity(mob, slot, out var item)
               && TryComp<PressureProtectionComponent>(item, out var protection) && protection.LowPressureMultiplier >= 100;
    }

    /// <summary>A loose tank worth swapping to: not a jetpack, charged, and holding air breathable at regulator pressure.</summary>
    public bool IsUsableSpare(EntityUid uid, GasTankComponent gas, float reserve = 300f)
    {
        return !HasComp<JetpackComponent>(uid)
               && gas.Air.Pressure > reserve * 2
               && IsBreathable(gas.Air, Atmospherics.OneAtmosphere);
    }

    private void TryReplaceLowTank(Entity<MobEvaComponent> ent)
    {
        var (mob, eva) = ent;
        if (!_inventory.TryGetSlotEntity(mob, eva.TankSlot, out var old)
            || !TryComp<GasTankComponent>(old, out var oldGas) || oldGas.Air.Pressure > eva.ReservePressure)
            return;

        var now = _timing.CurTime;
        var xform = Transform(mob);
        if (now < eva.NextTankSearch || xform.GridUid == null)
            return;

        EntityUid? spare = null;
        var anySpare = false;
        _spares.Clear();
        _lookup.GetEntitiesInRange(xform.Coordinates, SpareSearchRange, _spares, LookupFlags.Uncontained);
        foreach (var (candidate, gas) in _spares)
        {
            if (candidate == old || !IsUsableSpare(candidate, gas, eva.ReservePressure))
                continue;

            anySpare = true;
            if (!_interaction.InRangeUnobstructed(mob, candidate))
                continue;

            spare = candidate;
            break;
        }

        if (spare is not { } replacement)
        {
            eva.NextTankSearch = now + (anySpare ? eva.ReachBackoff : eva.SearchBackoff);
            return;
        }

        if (oldGas.IsConnected)
            _tanks.DisconnectFromInternals((old.Value, oldGas), mob);
        if (!_inventory.TryUnequip(mob, eva.TankSlot, silent: true))
            return;
        if (!_inventory.TryEquip(mob, replacement, eva.TankSlot, silent: true))
            _inventory.TryEquip(mob, old.Value, eva.TankSlot, silent: true);
    }

    /// <summary>
    /// Puts a mob in bad air on a tank it carries that holds breathable gas, when it has no full suit to be ready in.
    /// A tank of anything else, or one connected elsewhere, is passed over for the next.
    /// </summary>
    public void ConnectAnyTank(EntityUid mob, InternalsComponent? internals = null)
    {
        if (!Resolve(mob, ref internals, false) || internals.GasTankEntity != null || internals.BreathTools.Count == 0)
            return;

        foreach (var item in _inventory.GetHandOrInventoryEntities(mob))
        {
            if (!TryComp<GasTankComponent>(item, out var gas) || gas.IsConnected || gas.Air.Pressure <= 0f
                || HasComp<JetpackComponent>(item)
                || !IsBreathable(gas.Air, gas.OutputPressure)
                || !_tanks.CanConnectToInternals((item, gas)))
                continue;

            if (_tanks.ConnectToInternals((item, gas), mob))
                return;
        }
    }

    /// <summary>Whether the air where the mob stands is breathable with at most <paramref name="contaminants"/> kPa of other gases.</summary>
    public bool InBreathableAir(TransformComponent xform, float contaminants)
    {
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var air = _atmos.GetTileMixture(grid, xform.MapUid, _maps.TileIndicesFor(grid, map, xform.Coordinates));
        return air != null && _atmos.IsMixtureProbablySafe(air) && float.IsFinite(air.Pressure)
               && IsBreathable(air, air.Pressure, contaminants);
    }

    /// <summary>Whether the mix, regulated to the given pressure, has enough oxygen and almost nothing besides nitrogen.</summary>
    public static bool IsBreathable(GasMixture air, float pressure, float contaminantLimit = 0.1f)
    {
        if (air.TotalMoles <= 0 || !float.IsFinite(air.TotalMoles) || !float.IsFinite(pressure))
            return false;

        var pressurePerMole = pressure / air.TotalMoles;
        var oxygen = air.GetMoles(Gas.Oxygen);
        var contaminants = MathF.Max(0, air.TotalMoles - oxygen - air.GetMoles(Gas.Nitrogen));
        return oxygen * pressurePerMole >= MinOxygen && contaminants * pressurePerMole <= contaminantLimit;
    }
}

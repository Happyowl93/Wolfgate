using Content.Server._WG.GroundCover;
using Content.Shared._WG.Liquids;
using Content.Shared._WG.Vehicles.Hardpoint;
using Content.Shared._WG.Xenonids.Acid;
using Content.Shared.Clothing.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Examine;
using Content.Shared.IdentityManagement;
using Content.Shared._WG.Warmth;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Maps;
using Content.Shared.Mech.Components;
using Content.Shared.Mobs.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Liquids;

/// <summary>Cosmetic residue follows the exposed object. It never deals damage or duplicates the solution.</summary>
public sealed partial class WGCoatingSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private WGLiquidSystem _water = default!;
    [Dependency] private WGSeaSpillSystem _sea = default!;
    [Dependency] private WGBasinSystem _pools = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private WGGroundCoverSystem _weather = default!;

    private TimeSpan _next;
    private readonly List<EntityUid> _exposed = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGSurfaceTouchEvent>(OnTouch);
        SubscribeLocalEvent<WGCoatingComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<DidEquipEvent>(OnEquip);
        SubscribeLocalEvent<DidUnequipEvent>(OnUnequip);
        SubscribeLocalEvent<WGMachineAcidComponent, ComponentStartup>(OnAcid);
        SubscribeLocalEvent<WGMachineAcidComponent, ComponentShutdown>(OnAcidEnd);
    }

    /// <summary>Exposed bodies, garments and vehicles can carry a persistent mark.</summary>
    public bool CanCoat(EntityUid uid) => HasComp<MobStateComponent>(uid) || HasComp<MechComponent>(uid) ||
        HasComp<HardpointIntegrityComponent>(uid) || HasComp<ClothingComponent>(uid);

    private EntityUid Surface(EntityUid uid)
    {
        if (HasComp<InventoryComponent>(uid) &&
            (_inventory.TryGetSlotEntity(uid, "outerClothing", out var item) ||
             _inventory.TryGetSlotEntity(uid, "jumpsuit", out item)))
            return item.Value;
        return uid;
    }

    private void OnEquip(DidEquipEvent ev) => Changed(ev.Equipee, ev.Slot);
    private void OnUnequip(DidUnequipEvent ev) => Changed(ev.Equipee, ev.Slot);

    private void Changed(EntityUid uid, string slot)
    {
        if (slot is "outerClothing" or "jumpsuit" && !TerminatingOrDeleted(uid))
            Refresh(uid);
    }

    private void OnAcid(Entity<WGMachineAcidComponent> ent, ref ComponentStartup ev)
    {
        Show(ent, new WGStain(Color.FromHex("#ADFA43"), WGFinish.Acid, 0.85f,
            _random.NextFloat(1, 100), _time.CurTime + TimeSpan.FromSeconds(8)));
    }

    private void OnAcidEnd(Entity<WGMachineAcidComponent> ent, ref ComponentShutdown ev)
    {
        if (!TerminatingOrDeleted(ent.Owner))
            Show(ent, CompOrNull<WGCoatingComponent>(ent)?.Own ?? default);
    }

    private void OnExamine(Entity<WGCoatingComponent> ent, ref ExaminedEvent args)
    {
        var stain = ent.Comp.Visible;
        if (!args.IsInDetailsRange || stain.Coverage <= 0f)
            return;

        var wet = stain.WetUntil > _time.CurTime;
        if (!wet && Fades(stain.Finish) ||
            stain.Finish == WGFinish.Water && CompOrNull<WGWarmthComponent>(ent)?.Wetness >= 0.2f)
            return;

        var reagent = CompOrNull<WGCoatingComponent>(Surface(ent))?.Reagent;
        var liquid = stain.Finish switch
        {
            WGFinish.Alcohol => Loc.GetString("wg-coating-alcohol"),
            WGFinish.Blood => Loc.GetString("wg-coating-blood"),
            WGFinish.Water => Loc.GetString("wg-coating-water"),
            WGFinish.Acid => Loc.GetString("wg-coating-acid"),
            WGFinish.Oil => Loc.GetString("wg-coating-oil"),
            _ when reagent != null && _proto.TryIndex<ReagentPrototype>(reagent, out var proto) && proto.Recognizable
                => proto.LocalizedName,
            _ => Loc.GetString("wg-coating-unknown"),
        };
        var id = !wet ? "wg-coating-stained" : stain.Coverage >= 0.65f ? "wg-coating-soaked" : "wg-coating-damp";
        args.PushMarkup(Loc.GetString(id, ("target", Identity.Entity(ent, EntityManager)), ("liquid", liquid)));
    }

    private static bool Fades(WGFinish finish) => finish is WGFinish.Water or WGFinish.Alcohol;

    private void OnTouch(ref WGSurfaceTouchEvent ev)
    {
        var uid = ev.Target;
        if (TerminatingOrDeleted(uid) || !CanCoat(uid) || ev.Mixture.GetPrimaryReagentId() is not { } main)
            return;

        var dose = ev.Mixture.GetReagentQuantity(main).Float();
        var finish = main.Prototype switch
        {
            "Water" => WGFinish.Water,
            "Ethanol" => WGFinish.Alcohol,
            "Blood" or "CopperBlood" or "InsectBlood" or "AmmoniaBlood" or "ZombieBlood" => WGFinish.Blood,
            "SulfuricAcid" or "FluorosulfuricAcid" or "FerrochromicAcid" or "PolytrinicAcid" or "AcidSpit" => WGFinish.Acid,
            "Oil" or "SpaceLube" or "WeldingFuel" => WGFinish.Oil,
            _ => WGFinish.Stain,
        };
        if (main.Prototype == "SpaceCleaner")
            Wash(uid, dose * 0.5f);
        else if (finish == WGFinish.Water)
            Rinse(uid, dose);
        else
            Stain(uid, ev.Mixture.GetColor(_proto), finish,
                finish == WGFinish.Alcohol ? Math.Min(0.35f, dose / 45f) : dose / 18f, main.Prototype);
    }

    /// <summary>Apply a stain without creating a second chemical exposure, for example from a Wolfmed spurt.</summary>
    public void Stain(EntityUid target, Color tint, WGFinish finish, float amount, string? reagent = null)
    {
        if (amount <= 0 || !CanCoat(target) || TerminatingOrDeleted(target))
            return;

        var uid = Surface(target);
        var comp = EnsureComp<WGCoatingComponent>(uid);
        var old = comp.Own;
        var seed = old.Coverage > 0 ? old.Seed : _random.NextFloat(1, 100);
        if (old.Coverage > 0 && !Fades(old.Finish) && finish == WGFinish.Alcohol)
        {
            // Antiseptic wets an existing mark without painting over it or washing it away.
            comp.Own = old with { WetUntil = _time.CurTime + TimeSpan.FromSeconds(9) };
            Refresh(uid);
            if (uid != target)
                Refresh(target);
            return;
        }
        if (old.Coverage > 0 && !Fades(old.Finish))
        {
            tint = Color.InterpolateBetween(old.Tint, tint, amount / (amount + old.Coverage));
            if (old.Coverage > amount)
            {
                finish = old.Finish;
                reagent = comp.Reagent;
            }
            amount += old.Coverage;
        }
        comp.Reagent = reagent;
        comp.Own = new WGStain(tint.WithAlpha(1f), finish, Math.Min(1f, amount), seed,
            _time.CurTime + TimeSpan.FromSeconds(Fades(finish) ? 9 : 35));
        Refresh(uid);
        if (uid != target)
            Refresh(target);
    }

    private void Rinse(EntityUid target, float dose)
    {
        var uid = Surface(target);
        var stain = CompOrNull<WGCoatingComponent>(uid)?.Own ?? default;
        if (!Fades(stain.Finish) && stain.Coverage > dose * 0.12f)
        {
            Wash(target, dose * 0.12f);
            return;
        }

        var comp = EnsureComp<WGCoatingComponent>(uid);
        comp.Own = default;
        Stain(target, Color.FromHex("#94CFEF"), WGFinish.Water, Math.Min(0.7f, dose / 10f));
    }

    /// <summary>Wash the outside only. Xenonid acid still requires its timed wipe.</summary>
    public void Wash(EntityUid target, float strength = 1f)
    {
        var uid = Surface(target);
        if (!TryComp<WGCoatingComponent>(uid, out var comp) || comp.Own.Coverage <= 0)
            return;
        var left = comp.Own.Coverage - strength;
        comp.Own = left <= 0 ? default : comp.Own with { Coverage = left };
        Refresh(uid);
        if (target != uid)
            Refresh(target);
    }

    private void Refresh(EntityUid uid)
    {
        if (!HasComp<WGMachineAcidComponent>(uid))
            Show(uid, CompOrNull<WGCoatingComponent>(Surface(uid))?.Own ?? default);
    }

    private void Show(EntityUid uid, WGStain stain)
    {
        if (stain.Coverage <= 0)
        {
            if (!TryComp<WGCoatingComponent>(uid, out var existing))
                return;
            if (existing.Own.Coverage <= 0)
            {
                RemComp<WGCoatingComponent>(uid);
                return;
            }
        }
        var comp = EnsureComp<WGCoatingComponent>(uid);
        if (comp.Visible == stain)
            return;
        comp.Visible = stain;
        Dirty(uid, comp);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_time.CurTime < _next)
            return;
        _next = _time.CurTime + TimeSpan.FromSeconds(2);
        var query = EntityQueryEnumerator<WGCoatingComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var stain, out var xform))
        {
            if (stain.Visible.Coverage > 0 && (xform.GridUid == xform.ParentUid ||
                Fades(stain.Visible.Finish) && stain.Visible.WetUntil <= _time.CurTime))
                _exposed.Add(uid);
        }
        foreach (var uid in _exposed)
        {
            if (!TryComp<WGCoatingComponent>(uid, out var stain) || TerminatingOrDeleted(uid))
                continue;
            if (Fades(stain.Visible.Finish))
            {
                if (stain.Visible.WetUntil <= _time.CurTime)
                {
                    Wash(uid);
                    Refresh(uid);
                }
                continue;
            }
            var xform = Transform(uid);
            if (xform.GridUid is not { } grid || !_turf.TryGetTileRef(xform.Coordinates, out var tile))
                continue;
            var at = tile.Value.GridIndices;
            var column = _water.Contact(uid);
            if (HasComp<WGSwimBelowComponent>(grid) || column.Depth >= 0.45f && (column.Flood
                    ? CompOrNull<WGFloodComponent>(grid)?.Reagent == "Water"
                    : column.Infinite
                        ? _turf.GetContentTileDefinition(tile.Value).Reagent == "Water" && _sea.At(grid, at) == null
                        : _pools.Contents(grid, at) is { } pool && pool.GetTotalPrototypeQuantity("Water") == pool.Volume))
                Wash(uid, 0.35f);
            else if (xform.MapUid is { } map && _weather.GetPrecipitation(map).Rain > 0 && _weather.IsOpen(grid, at))
                Wash(uid, 0.07f);
        }
        _exposed.Clear();
    }
}

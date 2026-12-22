using Content.Server.Fluids.EntitySystems;
using Content.Shared._Common.Consent;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Content.Shared._WG.Intimacy;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Maps;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.Intimacy;

/// <summary>Private deposits stay on the recipient. Only explicitly spilled or collected chemistry enters the world.</summary>
public sealed partial class IntimacyFluidSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private GenitalConsentSystem _consent = default!;
    [Dependency] private SharedGenitalsSystem _genitals = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private PuddleSystem _puddles = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    private static readonly ProtoId<ConsentTogglePrototype> Toggle = "WGIntimacyFluids";
    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_cfg, WolfgateCVars.NsfwEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.AnatomyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.ClimaxEnabled, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyFluids, OnFlag);
        Subs.CVar(_cfg, WolfgateCVars.IntimacyPhysiology, enabled =>
        {
            if (!enabled)
                PurgeReserves(true);
        });
    }

    private void OnFlag(bool enabled)
    {
        if (enabled)
            return;

        Purge(true);
        PurgeReserves(true);
        ClearWorldFluid("WGCum", "WGClearFluid");
    }

    /// <summary>Remove only this reagent from existing puddles and containers on live shutdown.</summary>
    internal void ClearWorldFluid(params string[] ids)
    {
        var query = AllEntityQuery<SolutionComponent>();
        var affected = new List<Entity<SolutionComponent>>();
        while (query.MoveNext(out var uid, out var solution))
        {
            foreach (var id in ids)
            {
                if (solution.Solution.GetTotalPrototypeQuantity(id) <= 0)
                    continue;
                affected.Add((uid, solution));
                break;
            }
        }

        foreach (var entity in affected)
        {
            if (TerminatingOrDeleted(entity.Owner))
                continue;

            var solution = entity.Comp.Solution;
            foreach (var id in ids)
                solution.RemoveReagent(id, solution.Volume, ignoreReagentData: true);
            _solutions.UpdateChemicals(entity, needsReactionsProcessing: false);
        }
    }

    internal bool Allowed(EntityUid body)
    {
        return WolfgateCVars.AllowsClimax(_cfg) && _cfg.GetCVar(WolfgateCVars.IntimacyFluids)
            && _genitals.IsAdult(body) && _genitals.IsEligible(body) && _consent.TargetConsents(body)
            && _consent.HasStrictConsent(body, IntimacySystem.Toggle) && _consent.HasStrictConsent(body, Toggle)
            && HasComp<ActorComponent>(body);
    }

    private bool Owned(EntityUid body, PrivateFluidComponent fluid)
    {
        return Allowed(body) && Comp<ActorComponent>(body).PlayerSession.UserId == fluid.Player;
    }

    /// <summary>Refill lazily. Reading a private panel must never discard partial units.</summary>
    private PrivateReserveComponent? Reserve(EntityUid uid)
    {
        if (!_cfg.GetCVar(WolfgateCVars.IntimacyPhysiology))
            return null;

        var settings = Comp<GenitalsComponent>(uid).SourceProfile?.Physiology.Normalized() ?? new InteractionPhysiology();
        var owner = Comp<ActorComponent>(uid).PlayerSession.UserId;
        if (!TryComp<PrivateReserveComponent>(uid, out var reserve) || reserve.Player != owner)
        {
            reserve = EnsureComp<PrivateReserveComponent>(uid);
            reserve.Player = owner;
            reserve.Units = settings.Capacity;
        }

        reserve.Capacity = settings.Capacity;
        var elapsed = Math.Max(0, (_time.CurTime - reserve.LastUpdate).TotalMinutes);
        reserve.Units = Math.Min(reserve.Capacity, reserve.Units + settings.ProductionPerMinute * elapsed);
        reserve.LastUpdate = _time.CurTime;
        return reserve;
    }

    private void PurgeReserves(bool all)
    {
        var query = AllEntityQuery<PrivateReserveComponent>();
        while (query.MoveNext(out var uid, out var reserve))
        {
            if (all || !Allowed(uid) || Comp<ActorComponent>(uid).PlayerSession.UserId != reserve.Player)
                RemComp<PrivateReserveComponent>(uid);
        }
    }

    internal void DescribeReserve(EntityUid body, IntimacyView view)
    {
        if (!Allowed(body) || Reserve(body) is not { } reserve)
            return;

        view.Reserve = (int) reserve.Units;
        view.Capacity = reserve.Capacity;
    }

    /// <summary>One source of truth for chemistry, appearance and production limits.</summary>
    internal static (string Id, int Units) Production(GenitalsComponent anatomy)
    {
        if (anatomy.HasExternalOrgan(GenitalSlot.Penis) && anatomy.HasOrgan(GenitalSlot.Testicles)
            && (anatomy.Lost & GenitalSlotFlags.Testicles) == 0)
        {
            var units = Math.Clamp(4 + (anatomy.Testicles?.Step ?? 0), 5, 9);
            return (anatomy.SourceProfile?.Ejaculate == EjaculateType.Clear ? "WGClearFluid" : "WGCum", units);
        }

        return anatomy.HasExternalOrgan(GenitalSlot.Vagina) ? ("WGClearFluid", 3) : ("", 0);
    }

    private bool MayLeak(EntityUid body) => _cfg.GetCVar(WolfgateCVars.IntimacyLeaks)
        && _consent.HasStrictConsent(body, "WGIntimacyLeaks");

    internal bool CanDeposit(EntityUid source, EntityUid target)
    {
        return Allowed(source) && Allowed(target) && TryComp<GenitalsComponent>(source, out var anatomy)
            && Production(anatomy).Units > 0
            && Reserve(source) is not { Units: < 1 }
            && (!TryComp<PrivateFluidComponent>(target, out var fluid) || !Owned(target, fluid)
                || fluid.Surface.Volume + fluid.Face.Volume + fluid.Internal.Volume < PrivateFluidComponent.Capacity);
    }

    /// <summary>Bound total volume so releasing internal fluid always fits on the surface.</summary>
    internal bool Deposit(EntityUid source, EntityUid body, bool inside, ConceptionRoute route = ConceptionRoute.None,
        bool face = false, bool discreet = false)
    {
        return DepositUnits(source, body, inside, route, face, discreet) > 0;
    }

    internal int DepositUnits(EntityUid source, EntityUid body, bool inside, ConceptionRoute route,
        bool face, bool discreet)
    {
        if (!CanDeposit(source, body) || !TryComp<GenitalsComponent>(source, out var anatomy))
            return 0;

        if (TryComp<PrivateFluidComponent>(body, out var previous) && !Owned(body, previous))
            RemComp<PrivateFluidComponent>(body);

        var fluid = EnsureComp<PrivateFluidComponent>(body);
        fluid.Player = Comp<ActorComponent>(body).PlayerSession.UserId;
        var reserve = Reserve(source);
        var space = PrivateFluidComponent.Capacity - (fluid.Surface.Volume + fluid.Face.Volume + fluid.Internal.Volume).Int();
        var (id, units) = Production(anatomy);
        var amount = Math.Min(units, Math.Min(space, (int) (reserve?.Units ?? units)));
        var solution = inside ? fluid.Internal : face ? fluid.Face : fluid.Surface;
        var empty = solution.Volume == 0;
        solution.AddReagent(id, amount);
        if (reserve != null)
            reserve.Units -= amount;
        if (inside)
        {
            fluid.Routes |= route;
            // Keep a mixed deposit private once any part was received discreetly or without leak consent.
            fluid.PrivateInside = !empty && fluid.PrivateInside || discreet || !MayLeak(body);
            fluid.NextLeak = _time.CurTime + TimeSpan.FromSeconds(12);
        }
        else
        {
            fluid.PrivateOutside = fluid.PrivateOutside || discreet;
            fluid.DryAt = _time.CurTime + TimeSpan.FromMinutes(3);
        }
        return amount;
    }

    /// <summary>Preview or create a puddle on the actor's current tile. Retained water absorbs spills instead.</summary>
    internal int FloorUnits(EntityUid source, bool spill)
    {
        if (!Allowed(source) || !TryComp<GenitalsComponent>(source, out var anatomy)
            || !_turf.TryGetTileRef(Transform(source).Coordinates, out var tile)
            || tile.Value.Tile.IsEmpty || _turf.IsSpace(tile.Value)
            || _turf.GetContentTileDefinition(tile.Value) is { WGLiquidDepth: > 0 } or { WGBedDepth: > 0 } or { WGBasinDepth: > 0 })
            return 0;

        var (id, units) = Production(anatomy);
        var reserve = Reserve(source);
        var amount = Math.Min(units, (int) (reserve?.Units ?? units));
        if (!spill || amount <= 0)
            return amount;

        if (!_puddles.TrySpillAt(tile.Value, new Solution(id, amount), out _, sound: false))
            return 0;

        if (reserve != null)
            reserve.Units -= amount;
        return amount;
    }

    /// <summary>Limit transfers by available production, refill limits and free space.</summary>
    internal int TransferUnits(EntityUid source, EntityUid vessel, bool add)
    {
        if (!Allowed(source) || !TryComp<GenitalsComponent>(source, out var anatomy)
            || Production(anatomy).Units == 0
            || !TryComp<RefillableSolutionComponent>(vessel, out var refill)
            || !_solutions.TryGetRefillableSolution((vessel, refill, null), out var soln, out var solution))
            return 0;

        var reserve = Reserve(source);
        var (id, units) = Production(anatomy);
        var amount = Math.Min(Math.Min(units, (int) (reserve?.Units ?? units)),
            Math.Min(refill.MaxRefill?.Int() ?? units, solution.AvailableVolume.Int()));
        if (!add || amount <= 0)
            return amount;

        _solutions.TryAddReagent(soln.Value, id, amount, out var accepted);
        if (reserve != null)
            reserve.Units -= accepted.Int();
        return accepted.Int();
    }

    internal void Describe(EntityUid body, IntimacyView view)
    {
        if (!TryComp<PrivateFluidComponent>(body, out var fluid) || !Owned(body, fluid))
            return;

        view.InternalUnits = fluid.Internal.Volume.Int();
        view.RetainedRoutes = fluid.Routes;
        view.ExternalUnits = fluid.Surface.Volume.Int();
        view.FaceUnits = fluid.Face.Volume.Int();
        view.Dried = view.ExternalUnits + view.FaceUnits > 0 && _time.CurTime >= fluid.DryAt;
        view.Leaking = view.InternalUnits > 0 && MayLeak(body) && !fluid.PrivateInside;
    }

    /// <summary>Only the owner can release or spill a deposit. A failed spill keeps the original solution.</summary>
    internal bool Handle(EntityUid body, IntimacyCommand command)
    {
        if (!TryComp<PrivateFluidComponent>(body, out var fluid) || !Owned(body, fluid))
            return false;

        switch (command)
        {
            case IntimacyCommand.ReleaseFluid when fluid.Internal.Volume > 0:
                fluid.Routes = ConceptionRoute.None;
                fluid.PrivateOutside |= fluid.PrivateInside;
                fluid.DryAt = _time.CurTime + TimeSpan.FromMinutes(3);
                fluid.Surface.AddSolution(fluid.Internal.SplitSolution(fluid.Internal.Volume), _proto);
                return true;
            case IntimacyCommand.Spill when fluid.Surface.Volume + fluid.Face.Volume > 0 && _time.CurTime < fluid.DryAt:
                var spill = fluid.Surface.Clone();
                spill.AddSolution(fluid.Face.Clone(), _proto);
                if (!_puddles.TrySpillAt(body, spill, out _, sound: false))
                    return false;
                break;
            case IntimacyCommand.Wipe when fluid.Surface.Volume + fluid.Face.Volume > 0:
                break;
            default:
                return false;
        }

        Wash(body);
        return true;
    }

    /// <summary>Clean showers and wiping only remove exposed fluid.</summary>
    public void Wash(EntityUid body)
    {
        EntityManager.System<BladderSystem>().Wash(body);
        if (!TryComp<PrivateFluidComponent>(body, out var fluid))
            return;

        fluid.Surface.RemoveAllSolution();
        fluid.Face.RemoveAllSolution();
        fluid.PrivateOutside = false;
        if (fluid.Internal.Volume == 0)
            RemComp<PrivateFluidComponent>(body);
    }

    /// <summary>Commit exactly one unit only when the world accepts the spill.</summary>
    internal bool Leak(EntityUid body, PrivateFluidComponent fluid)
    {
        if (fluid.Internal.Volume < 1 || !Owned(body, fluid))
            return false;
        if (!MayLeak(body))
            fluid.PrivateInside = true;
        if (fluid.PrivateInside || _time.CurTime < fluid.NextLeak)
            return false;

        fluid.NextLeak = _time.CurTime + TimeSpan.FromSeconds(12);
        var spill = fluid.Internal.Clone().SplitSolution(1);
        if (!_puddles.TrySpillAt(body, spill, out _, sound: false))
            return false;
        fluid.Internal.SplitSolution(1);
        if (fluid.Internal.Volume == 0)
            fluid.Routes = ConceptionRoute.None;
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_time.CurTime < _nextCheck || !_cfg.GetCVar(WolfgateCVars.IntimacyFluids))
            return;

        _nextCheck = _time.CurTime + TimeSpan.FromSeconds(1);
        Purge(false);
        PurgeReserves(false);
        var interactions = EntityManager.System<IntimacySystem>();
        var query = AllEntityQuery<PrivateFluidComponent>();
        while (query.MoveNext(out var uid, out var fluid))
        {
            if (!Owned(uid, fluid))
                continue;
            var leak = Leak(uid, fluid);
            if (leak || fluid.Surface.Volume + fluid.Face.Volume > 0)
                interactions.Residue(uid, fluid, _time.CurTime >= fluid.DryAt, leak);
            if (fluid.Surface.Volume + fluid.Face.Volume + fluid.Internal.Volume == 0)
                RemComp<PrivateFluidComponent>(uid);
        }
    }

    private void Purge(bool all)
    {
        var query = AllEntityQuery<PrivateFluidComponent>();
        while (query.MoveNext(out var uid, out var fluid))
        {
            if (all || !Owned(uid, fluid))
                RemComp<PrivateFluidComponent>(uid);
        }
    }
}

/// <summary>Server-only chemistry, outside the public solution scanner and replay state.</summary>
[RegisterComponent]
public sealed partial class PrivateFluidComponent : Component
{
    internal const int Capacity = 50;
    internal ConceptionRoute Routes;
    internal readonly Solution Face = new() { MaxVolume = Capacity };
    internal bool PrivateInside;
    internal bool PrivateOutside;
    internal TimeSpan DryAt;
    internal TimeSpan NextLeak;
    internal readonly Solution Surface = new() { MaxVolume = Capacity };
    internal readonly Solution Internal = new() { MaxVolume = Capacity };
    internal NetUserId Player;
}

/// <summary>Private production state follows the current player on this body only.</summary>
[RegisterComponent]
public sealed partial class PrivateReserveComponent : Component
{
    internal NetUserId Player;
    internal double Units;
    internal int Capacity;
    internal TimeSpan LastUpdate;
}

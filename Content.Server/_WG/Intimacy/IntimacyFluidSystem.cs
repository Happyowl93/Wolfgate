using Content.Server.Fluids.EntitySystems;
using Content.Shared._Common.Consent;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Content.Shared._WG.Intimacy;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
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
        ClearWorldFluid();
    }

    /// <summary>Remove only this reagent from existing puddles and containers on live shutdown.</summary>
    private void ClearWorldFluid()
    {
        var query = AllEntityQuery<SolutionComponent>();
        var affected = new List<Entity<SolutionComponent>>();
        while (query.MoveNext(out var uid, out var solution))
        {
            if (solution.Solution.GetTotalPrototypeQuantity("WGCum") > 0)
                affected.Add((uid, solution));
        }

        foreach (var entity in affected)
        {
            if (TerminatingOrDeleted(entity.Owner))
                continue;

            var solution = entity.Comp.Solution;
            solution.RemoveReagent("WGCum", solution.Volume, ignoreReagentData: true);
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

    internal bool CanDeposit(EntityUid source, EntityUid target)
    {
        return Allowed(source) && Allowed(target) && HasComp<GenitalsComponent>(source)
            && Reserve(source) is not { Units: < 1 }
            && (!TryComp<PrivateFluidComponent>(target, out var fluid) || !Owned(target, fluid)
                || fluid.Surface.Volume + fluid.Internal.Volume < PrivateFluidComponent.Capacity);
    }

    /// <summary>Bound total volume so releasing internal fluid always fits on the surface.</summary>
    internal bool Deposit(EntityUid source, EntityUid body, bool inside, ConceptionRoute route = ConceptionRoute.None)
    {
        if (!CanDeposit(source, body) || !TryComp<GenitalsComponent>(source, out var anatomy))
            return false;

        if (TryComp<PrivateFluidComponent>(body, out var previous) && !Owned(body, previous))
            RemComp<PrivateFluidComponent>(body);

        var fluid = EnsureComp<PrivateFluidComponent>(body);
        fluid.Player = Comp<ActorComponent>(body).PlayerSession.UserId;
        var reserve = Reserve(source);
        var space = PrivateFluidComponent.Capacity - (fluid.Surface.Volume + fluid.Internal.Volume).Int();
        var amount = Math.Min(5, Math.Min(space, (int) (reserve?.Units ?? 5)));

        var solution = inside ? fluid.Internal : fluid.Surface;
        // Select from the sender's profile, never a reagent ID supplied by the interaction request.
        switch (anatomy.SourceProfile?.Ejaculate ?? EjaculateType.Cum)
        {
            case EjaculateType.Cum:
                solution.AddReagent("WGCum", amount);
                if (reserve != null)
                    reserve.Units -= amount;
                if (inside)
                    fluid.Routes |= route;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Limit transfers by available production, refill limits and free space.</summary>
    internal int TransferUnits(EntityUid source, EntityUid vessel, bool add)
    {
        if (!Allowed(source) || !TryComp<GenitalsComponent>(source, out var anatomy)
            || (anatomy.SourceProfile?.Ejaculate ?? EjaculateType.Cum) != EjaculateType.Cum
            || !TryComp<RefillableSolutionComponent>(vessel, out var refill)
            || !_solutions.TryGetRefillableSolution((vessel, refill, null), out var soln, out var solution))
            return 0;

        var reserve = Reserve(source);
        var amount = Math.Min(Math.Min(5, (int) (reserve?.Units ?? 5)),
            Math.Min(refill.MaxRefill?.Int() ?? 5, solution.AvailableVolume.Int()));
        if (!add || amount <= 0)
            return amount;

        _solutions.TryAddReagent(soln.Value, "WGCum", amount, out var accepted);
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
                fluid.Surface.AddSolution(fluid.Internal.SplitSolution(fluid.Internal.Volume), _proto);
                return true;
            case IntimacyCommand.Spill when fluid.Surface.Volume > 0:
                if (!_puddles.TrySpillAt(body, fluid.Surface.Clone(), out _, sound: false))
                    return false;
                break;
            case IntimacyCommand.Wipe when fluid.Surface.Volume > 0:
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
        if (!TryComp<PrivateFluidComponent>(body, out var fluid))
            return;

        fluid.Surface.RemoveAllSolution();
        if (fluid.Internal.Volume == 0)
            RemComp<PrivateFluidComponent>(body);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_time.CurTime < _nextCheck || !_cfg.GetCVar(WolfgateCVars.IntimacyFluids))
            return;

        _nextCheck = _time.CurTime + TimeSpan.FromSeconds(1);
        Purge(false);
        PurgeReserves(false);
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

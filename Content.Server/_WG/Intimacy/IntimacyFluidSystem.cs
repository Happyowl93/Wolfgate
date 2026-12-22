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

/// <summary>Private deposits stay on the recipient. Only explicitly spilled chemistry enters the world.</summary>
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
    }

    private void OnFlag(bool enabled)
    {
        if (enabled)
            return;

        Purge(true);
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

    /// <summary>Bound total volume so releasing internal fluid always fits on the surface.</summary>
    internal void Deposit(EntityUid source, EntityUid body, bool inside)
    {
        if (!Allowed(source) || !Allowed(body) || !TryComp<GenitalsComponent>(source, out var anatomy))
            return;

        if (TryComp<PrivateFluidComponent>(body, out var previous) && !Owned(body, previous))
            RemComp<PrivateFluidComponent>(body);

        var fluid = EnsureComp<PrivateFluidComponent>(body);
        fluid.Player = Comp<ActorComponent>(body).PlayerSession.UserId;
        if (fluid.Surface.Volume + fluid.Internal.Volume >= PrivateFluidComponent.Capacity)
            return;

        var solution = inside ? fluid.Internal : fluid.Surface;
        // Select from the sender's profile, never a reagent ID supplied by the interaction request.
        switch (anatomy.SourceProfile?.Ejaculate ?? EjaculateType.Cum)
        {
            case EjaculateType.Cum:
                solution.AddReagent("WGCum", 5);
                break;
        }
    }

    internal void Describe(EntityUid body, IntimacyView view)
    {
        if (!TryComp<PrivateFluidComponent>(body, out var fluid) || !Owned(body, fluid))
            return;

        view.InternalUnits = fluid.Internal.Volume.Int();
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
    internal readonly Solution Surface = new() { MaxVolume = Capacity };
    internal readonly Solution Internal = new() { MaxVolume = Capacity };
    internal NetUserId Player;
}

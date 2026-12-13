using Content.Server.Body.Components;
using Content.Shared._Goobstation.Flashbang;
using Content.Shared._WG.BioAugments;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;

namespace Content.Server._WG.BioAugments;

/// <summary>Blood removed by bleeding, before it accumulates into a puddle.</summary>
[ByRefEvent]
public readonly record struct WGBloodLostEvent(FixedPoint2 Volume);

/// <summary>Temporary light sensitivity while an unmodified body clears circulating goo.</summary>
[RegisterComponent]
public sealed partial class WGBioExposureComponent : Component
{
    public TimeSpan NextTick;
}

public sealed partial class WGBioAugmentSystem
{
    [Dependency] private DamageableSystem _damage = default!;

    private const int BleedLossPercent = 10;

    /// <summary>Absorb new goo immediately so draws, purges and transfusions cannot access stored fuel.</summary>
    private void OnBloodChanged(Entity<BloodstreamComponent> ent, ref SolutionContainerChangedEvent args)
    {
        if (args.SolutionId != ent.Comp.ChemicalSolutionName || TerminatingOrDeleted(ent))
            return;

        var volume = args.Solution.GetTotalPrototypeQuantity(Goo);
        if (!TryComp<WGBioHostComponent>(ent, out var host))
        {
            if (volume > 0 && !HasComp<WGBioExposureComponent>(ent))
            {
                EnsureComp<WGBioExposureComponent>(ent).NextTick = _time.CurTime + TimeSpan.FromSeconds(10);
                Warn(ent, "wg-bio-exposure");
            }
            else if (volume == 0 && HasComp<WGBioExposureComponent>(ent))
                RemComp<WGBioExposureComponent>(ent);
            return;
        }

        if (volume <= 0 || !_solutions.ResolveSolution(ent.Owner, ent.Comp.ChemicalSolutionName, ref ent.Comp.ChemicalSolution))
            return;

        RemoveGoo(ent.Comp.ChemicalSolution.Value, volume);
        host.Reserve.Absorb(volume);
        Refresh(ent, host);
    }

    /// <summary>Carry sub-unit costs across small bleeds independently of the upkeep timer.</summary>
    private void OnBloodLost(Entity<WGBioHostComponent> ent, ref WGBloodLostEvent args)
    {
        var host = ent.Comp;
        var state = host.Reserve;
        if (args.Volume <= 0 || host.Sleeping || state.Fuel == 0 || _mobs.IsDead(ent))
            return;

        var scaled = args.Volume.Value * WGBioReserve.Hundredth * BleedLossPercent + host.BleedRemainder;
        var before = state.Fuel;
        state.Fuel = Math.Max(0, before - scaled / 100);
        host.BleedRemainder = state.Fuel == 0 ? 0 : scaled % 100;
        if (before == state.Fuel)
            return;

        WarnDepletion(ent, before, state.Fuel);
        if (state.Fuel == 0)
        {
            Refresh(ent, host);
            return;
        }
        var status = Comp<WGBioStatusComponent>(ent);
        status.State = state.Pack();
        Dirty(ent, status);
    }

    private void RemoveGoo(Entity<SolutionComponent> stream, FixedPoint2 amount)
    {
        // Removing a fraction across several reagent data variants can round every share to zero.
        var solution = stream.Comp.Solution;
        for (var i = solution.Contents.Count - 1; i >= 0 && amount > 0; i--)
        {
            var (id, quantity) = solution.Contents[i];
            if (id.Prototype == Goo)
                amount -= solution.RemoveReagent(id, FixedPoint2.Min(amount, quantity));
        }
        _solutions.UpdateChemicals(stream, needsReactionsProcessing: false);
    }

    private void WarnDepletion(EntityUid uid, int before, int after)
    {
        if (before > 0 && after == 0)
            Warn(uid, "wg-bio-starved");
        else if (before >= WGBioReserve.Capacity / 5 && after < WGBioReserve.Capacity / 5)
            Warn(uid, "wg-bio-warning");
    }

    private void OnExposureFlash(Entity<WGBioExposureComponent> ent, ref FlashDurationMultiplierEvent args)
    {
        args.Multiplier *= 1.5f;
    }

    /// <summary>Unadapted bodies clear up to five units every ten seconds at a cost in poison damage.</summary>
    private void UpdateExposure(TimeSpan now)
    {
        var query = EntityQueryEnumerator<WGBioExposureComponent, BloodstreamComponent>();
        while (query.MoveNext(out var uid, out var exposure, out var blood))
        {
            if (exposure.NextTick > now || !_mobs.IsAlive(uid))
                continue;
            exposure.NextTick = now + TimeSpan.FromSeconds(10);
            if (!_solutions.ResolveSolution(uid, blood.ChemicalSolutionName, ref blood.ChemicalSolution, out var stream))
                continue;
            var cleared = FixedPoint2.Min(5, stream.GetTotalPrototypeQuantity(Goo));
            if (cleared <= 0)
                continue;
            RemoveGoo(blood.ChemicalSolution.Value, cleared);
            var injury = new DamageSpecifier();
            injury.DamageDict["Poison"] = cleared;
            _damage.TryChangeDamage(uid, injury, ignoreResistances: true);
        }
    }
}

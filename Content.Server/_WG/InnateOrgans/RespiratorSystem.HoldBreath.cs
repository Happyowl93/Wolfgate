using Content.Server._WG.InnateOrgans;
using Content.Server.Body.Components;
using Content.Shared._Shitmed.Body.Organ;
using Content.Shared._WG.InnateOrgans;
using Content.Shared._WG.Liquids;
using Content.Shared.Bed.Sleep;
using Content.Shared.Damage.Components;

namespace Content.Server.Body.Systems;

// Holding one's breath by choice, in any air. It costs what a diver's held breath does.
public sealed partial class RespiratorSystem
{
    [Dependency] private HoldBreathSystem _wgHoldBreath = default!;

    /// <summary>Whether a body is awake, not suffocating yet and has the stamina to hold its breath.</summary>
    public bool WgCanHoldBreath(EntityUid uid)
    {
        return TryComp<RespiratorComponent>(uid, out var respirator)
            && respirator.Saturation > respirator.SuffocationThreshold && respirator.SuffocationCycles == 0
            && TryComp<StaminaComponent>(uid, out var stamina) && WGSwimming.Reserve(stamina) > 0f
            && _mobState.IsAlive(uid) && !HasComp<SleepingComponent>(uid) && !HasComp<DebrainedComponent>(uid)
            && !_wolfmedBreathing.BreathingSuppressed(uid);
    }

    /// <summary>Pays for a breath held by choice, or lets it go when the body can't hold it any longer.</summary>
    private bool WgHoldBreathByChoice(EntityUid uid, RespiratorComponent respirator)
    {
        if (!TryComp<WGBreathHoldComponent>(uid, out var hold) || !hold.Holding)
            return false;

        if (!WgCanHoldBreath(uid) || !TryComp<StaminaComponent>(uid, out var stamina))
        {
            _wgHoldBreath.GiveOut((uid, hold));
            return false;
        }

        _wgSea.SpendEffort(uid, stamina, BreathEffortPerSecond * (float) respirator.UpdateInterval.TotalSeconds);
        return true;
    }
}

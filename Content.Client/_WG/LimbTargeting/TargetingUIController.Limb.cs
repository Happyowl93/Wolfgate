using Content.Shared._Shitmed.Targeting;
using Content.Shared._WG.LimbTargeting;

namespace Content.Client._Shitmed.UserInterface.Systems.Targeting;

public sealed partial class TargetingUIController
{
    /// <summary>What was last asked for, as the server's answer comes a moment later.</summary>
    private (TargetBodyPart Part, byte Limb) _wgAimed;

    /// <summary>The zone already targeted was picked again: aims at the next of its limbs.</summary>
    private void WgCycleLimb(TargetBodyPart part, byte current)
    {
        if (!WGLimbTargeting.HasLimbs(part))
            return;

        WgSetLimb(part, WGLimbTargeting.Next(_wgAimed.Part == part ? _wgAimed.Limb : current));
    }

    /// <summary>Aims at one limb of a zone, or at any with 0.</summary>
    public void WgAim(TargetBodyPart part, byte limb)
    {
        if (_playerManager.LocalEntity is not { } user
            || !_entManager.TryGetComponent<TargetingComponent>(user, out var targeting))
            return;

        if (targeting.Target != part || _wgAimed.Part != part)
            CycleTarget(part);

        // A body saved before zones were limited can have limbs past the ones that can be told apart: any of them, then.
        if (WGLimbTargeting.HasLimbs(part))
            WgSetLimb(part, limb > WGLimbTargeting.MaxLimb ? (byte) 0 : limb);
    }

    private void WgSetLimb(TargetBodyPart part, byte limb)
    {
        _wgAimed = (part, limb);
        _net.SendSystemNetworkMessage(new WGTargetLimbEvent(limb));
        TargetingControl?.WgShowLimb(part, limb);
    }

    /// <summary>A zone was targeted anew, which aims at any of its limbs.</summary>
    private void WgTargeted(TargetBodyPart part)
    {
        _wgAimed = (part, 0);
        TargetingControl?.WgShowLimb(part, 0);
    }

    /// <summary>Shows what a body just taken control of aims at.</summary>
    private void WgShowTarget(TargetingComponent targeting)
    {
        _wgAimed = (targeting.Target, targeting.Limb);
        TargetingControl?.WgShowLimb(targeting.Target, targeting.Limb);
    }
}

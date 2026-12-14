using Content.Shared._WG.Wolfmed.Life;
using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared.StatusIcon;
using Robust.Shared.Prototypes;

namespace Content.Client.Overlays;

public sealed partial class ShowHealthIconsSystem
{
    /// <summary>
    /// ARREST: a body whose heart has stopped is MobState.Critical and looks dead to everyone examining it.
    /// A medical HUD is what tells the two apart, so an arrested patient wears a flatline instead of the
    /// ordinary critical icon.
    /// </summary>
    private static readonly ProtoId<HealthIconPrototype> ArrestIcon = "WGHealthIconWolfmedArrest";
    private static readonly ProtoId<HealthIconPrototype> CriticalIcon = "HealthIconCritical";

    /// <summary>M1a: whether the local player sees health icons, for the Call for help flag.</summary>
    public bool WolfmedHudActive => IsActive;

    private HealthIconPrototype? WolfmedArrestIcon(EntityUid uid)
    {
        if (HasComp<WolfmedCardiacArrestComponent>(uid) && _prototypeMan.TryIndex(ArrestIcon, out var icon))
            return icon;

        if (TryComp<WolfmedConsciousnessComponent>(uid, out var vitals) &&
            vitals.Reading.Condition is WolfmedCondition.Downed or WolfmedCondition.Severe)
            return _prototypeMan.Index(CriticalIcon);

        return null;
    }
}

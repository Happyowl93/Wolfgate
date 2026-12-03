using Robust.Shared.GameStates;
using Robust.Shared.Timing;

namespace Content.Shared._WG.EnergyShield;

/// <summary>On a body while one of its energy shields is switched on; a body runs one at a time.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class WGEnergyShieldWearerComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Shield;

    /// <summary>The last hit the field took, so Wolfmed's routed pass of the same hit is not charged twice.</summary>
    [ViewVariables]
    public EntityUid? LastTool;

    [ViewVariables]
    public GameTick LastTick;

    /// <summary>Server-side: no "a blow passes through" popup before this, so a melee brawl doesn't spam it.</summary>
    [ViewVariables]
    public TimeSpan NextPassPopup;
}

/// <summary>Overrides the armour class a suit's coefficients would give it, for the energy shield lockout.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WGShieldArmorClassComponent : Component
{
    [DataField(required: true)]
    public WGShieldArmorClass Class;
}

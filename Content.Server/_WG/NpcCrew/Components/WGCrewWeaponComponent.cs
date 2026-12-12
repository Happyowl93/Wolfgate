namespace Content.Server._WG.NpcCrew.Components;

/// <summary>The weapon a crewman has drawn and the equipment slot it goes back into, and the hostile he braces for.</summary>
[RegisterComponent]
public sealed partial class WGCrewWeaponComponent : Component
{
    [ViewVariables]
    public EntityUid? Drawn;

    [ViewVariables]
    public string? HolsterSlot;

    /// <summary>The hostile whose approach he covers, while <see cref="BracedUntil"/> has not passed.</summary>
    [ViewVariables]
    public EntityUid? Braced;

    /// <summary>When he stops counting as braced unless the brace is renewed.</summary>
    [ViewVariables]
    public TimeSpan BracedUntil;

    /// <summary>When he started covering <see cref="Braced"/> without seeing it.</summary>
    [ViewVariables]
    public TimeSpan BraceSince;

    /// <summary>When the brace next checks whether it still holds.</summary>
    [ViewVariables]
    public TimeSpan NextBraceCheck;
}

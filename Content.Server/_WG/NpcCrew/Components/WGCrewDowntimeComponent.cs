namespace Content.Server._WG.NpcCrew.Components;

/// <summary>
/// A crewman who takes breaks between duties: a snack or a drink from a vending machine aboard, eaten in a free seat,
/// or just a sit-down, and the rubbish in a disposal unit after. Only at Code Green with nothing else to do. The break
/// itself is the <c>WGCrewBreakCompound</c> tree; <see cref="Systems.WGCrewDowntimeSystem"/> says when one is due and
/// calls it off.
/// </summary>
[RegisterComponent]
public sealed partial class WGCrewDowntimeComponent : Component
{
    /// <summary>Shortest time between breaks.</summary>
    [DataField]
    public TimeSpan MinGap = TimeSpan.FromMinutes(8);

    /// <summary>Longest time between breaks.</summary>
    [DataField]
    public TimeSpan MaxGap = TimeSpan.FromMinutes(16);

    /// <summary>A break that has gone on this long is over, wherever it got to.</summary>
    [DataField]
    public TimeSpan MaxBreak = TimeSpan.FromMinutes(5);

    /// <summary>Whether he is on a break now.</summary>
    [ViewVariables]
    public bool OnBreak;

    [ViewVariables]
    public TimeSpan NextBreak;

    [ViewVariables]
    public TimeSpan Started;
}

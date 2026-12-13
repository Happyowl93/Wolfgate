namespace Content.Server._WG.Numob.Ship;

/// <summary>
/// Marks a numob that is a ship's crewman: the crew rules pick its hostiles and its duties replace idling.
/// </summary>
[RegisterComponent]
public sealed partial class MobShipCrewComponent : Component
{
    /// <summary>Seconds between checks that a crewman with a hostile has his weapon out and loaded.</summary>
    [DataField]
    public float ReadyInterval = 0.5f;

    /// <summary>When the weapon is next checked.</summary>
    [ViewVariables]
    public TimeSpan NextReady;

    /// <summary>Seconds between looks at what the ship needs.</summary>
    [DataField]
    public float SurveyInterval = 5f;

    /// <summary>Seconds the ship has to be damaged before the crew turns to it.</summary>
    [DataField]
    public float RepairReaction = 20f;

    /// <summary>Seconds before the crew tries again the repairs it gave up on.</summary>
    [DataField]
    public float RepairRetry = 30f;
}

/// <summary>Raised on a mob with <see cref="MobShipCrewComponent"/> for each faction hostile it senses.</summary>
[ByRefEvent]
public record struct MobHostileCheckEvent(EntityUid Hostile, bool Allowed = true);

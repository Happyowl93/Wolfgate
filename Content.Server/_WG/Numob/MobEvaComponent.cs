namespace Content.Server._WG.Numob;

/// <summary>
/// Lets a mob breathe where the air is bad: it goes on internals from its suit tank or any breathable tank it carries,
/// swaps a run-down suit tank for a charged one in reach, and comes off internals in good air. See
/// <see cref="MobEvaSystem"/>; walking out of air that hurts is <see cref="MobHazardComponent"/>'s.
/// </summary>
[RegisterComponent]
public sealed partial class MobEvaComponent : Component
{
    /// <summary>How often the mob checks its air.</summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(0.5);

    /// <summary>The slot its suit tank hangs in.</summary>
    [DataField]
    public string TankSlot = "suitstorage";

    /// <summary>Tank pressure, in kPa, at or below which the tank counts as run down.</summary>
    [DataField]
    public float ReservePressure = 300f;

    /// <summary>Other gases, in kPa, a mob on internals waits to fall below before it takes them off.</summary>
    [DataField]
    public float CleanAir = 0.5f;

    /// <summary>Other gases, in kPa, above which a mob off internals puts them on.</summary>
    [DataField]
    public float FoulAir = 1f;

    /// <summary>How long internals stay on in good air after the mob got ready for bad air, as before going out.</summary>
    [DataField]
    public TimeSpan KeepOn = TimeSpan.FromSeconds(5);

    /// <summary>How long before looking again for a spare tank when none was found, or none was in reach.</summary>
    [DataField]
    public TimeSpan SearchBackoff = TimeSpan.FromSeconds(10);

    /// <summary>How long before looking again when a spare tank was seen but out of reach.</summary>
    [DataField]
    public TimeSpan ReachBackoff = TimeSpan.FromSeconds(1);

    /// <summary>When the mob next checks its air.</summary>
    [ViewVariables]
    public TimeSpan NextCheck;

    /// <summary>Internals stay on in good air until this time.</summary>
    [ViewVariables]
    public TimeSpan PreparedUntil;

    /// <summary>When the mob may next look for a spare tank.</summary>
    [ViewVariables]
    public TimeSpan NextTankSearch;
}

/// <summary>
/// Raised on a mob with <see cref="MobEvaComponent"/> each air check, before numob sees to its internals, so a module
/// can dress it, top its tank up or send it to air of its own choosing. <see cref="Safe"/> counts the mob's immunity;
/// <see cref="Breathable"/> is the air alone.
/// </summary>
[ByRefEvent]
public readonly record struct MobEvaCheckEvent(bool Safe, bool Breathable);

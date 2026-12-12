namespace Content.Server._WG.Numob;

/// <summary>Marks a melee mob whose steering circles its target between swings.</summary>
[RegisterComponent]
public sealed partial class ActiveMeleeFootworkComponent : Component
{
    /// <summary>Which way the mob circles, 1 or -1.</summary>
    [ViewVariables]
    public float Side = 1f;

    /// <summary>When the mob next picks a side to circle.</summary>
    [ViewVariables]
    public TimeSpan NextFlip;

    /// <summary>The mob stands facing its target after a swing until this time.</summary>
    [ViewVariables]
    public TimeSpan HoldUntil;
}

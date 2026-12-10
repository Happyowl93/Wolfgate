namespace Content.Server._WG.Numob;

/// <summary>Settings for how a melee mob moves around its target.</summary>
[RegisterComponent]
public sealed partial class MobMeleeFootworkComponent : Component
{
    /// <summary>Share of the weapon's range the mob keeps from its target between swings.</summary>
    [DataField]
    public float HoldFraction = 0.8f;

    /// <summary>Seconds ahead of a moving target the mob steers at when out of reach. 0 chases its tile.</summary>
    [DataField]
    public float LeadTime = 0.4f;

    /// <summary>Shortest time before the mob picks the side it circles again.</summary>
    [DataField]
    public TimeSpan FlipMin = TimeSpan.FromSeconds(1.5);

    /// <summary>Longest time before the mob picks the side it circles again.</summary>
    [DataField]
    public TimeSpan FlipMax = TimeSpan.FromSeconds(3.5);
}

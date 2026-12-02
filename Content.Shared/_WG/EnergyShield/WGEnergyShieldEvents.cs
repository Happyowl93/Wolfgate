namespace Content.Shared._WG.EnergyShield;

/// <summary>How a hit reached the wearer.</summary>
public enum WGShieldHitKind : byte
{
    /// <summary>Melee, explosions, environment and anything else without a ranged tool.</summary>
    Other,
    Projectile,
    Hitscan,
    Thrown,
}

/// <summary>
/// Raised on an energy shield before it takes a hit or stamina, so other systems (traits, augments, weapon modes) can
/// change whether it stops it and what it costs.
/// </summary>
[ByRefEvent]
public record struct WGEnergyShieldBlockAttemptEvent(
    EntityUid Wearer,
    EntityUid? Origin,
    EntityUid? Tool,
    WGShieldHitKind Kind,
    bool Stamina,
    bool Blocked,
    float CostMultiplier = 1f);

namespace Content.Server._WG.Remade.Director;

/// <summary>Raised broadcast when any gun fires, for systems that react to the noise.</summary>
/// <param name="Quiet">The gun is silent or suppressed.</param>
[ByRefEvent]
public readonly record struct WGGunHeardEvent(EntityUid Gun, EntityUid User, bool Quiet);

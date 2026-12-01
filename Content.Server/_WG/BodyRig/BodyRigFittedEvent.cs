namespace Content.Server._WG.BodyRig;

/// <summary>
/// Raised on a humanoid whose profile or stored appearance has a custom body once its limbs are fitted to it, or it turns out there is
/// none to fit them to.
/// </summary>
[ByRefEvent]
public record struct BodyRigFittedEvent;

/// <summary>Raised on a humanoid when its custom body was fitted to it or taken off, or a part of it was lost or put back.</summary>
[ByRefEvent]
public record struct BodyRigPresentEvent;

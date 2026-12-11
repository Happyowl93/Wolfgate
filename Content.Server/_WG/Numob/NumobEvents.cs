namespace Content.Server._WG.Numob;

/// <summary>Raised on a mob when a hostile's projectile flies past it.</summary>
[ByRefEvent]
public readonly record struct MobNearMissEvent(EntityUid Shooter);

/// <summary>Raised on a mob when it fires a gun.</summary>
[ByRefEvent]
public readonly record struct MobFiredEvent;

/// <summary>Raised on an item a mob considers using, with the search that found it. A handler sets cancelled to skip it.</summary>
[ByRefEvent]
public record struct MobItemCandidateEvent(EntityUid User, MobItemQuery Query, bool Cancelled = false);

/// <summary>
/// Raised on a mob as it senses, with the hostiles near enough to notice and the ones it already knows. A handler
/// with its own rules of engagement adds hostiles to the first and removes those it won't fight from both.
/// </summary>
[ByRefEvent]
public readonly record struct MobSenseHostilesEvent(List<EntityUid> Hostiles, List<MobKnownHostile> Known);

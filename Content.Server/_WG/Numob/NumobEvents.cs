namespace Content.Server._WG.Numob;

/// <summary>Raised on a mob when a hostile's projectile flies past it.</summary>
[ByRefEvent]
public readonly record struct MobNearMissEvent(EntityUid Shooter);

/// <summary>Raised on a mob when it fires a gun.</summary>
[ByRefEvent]
public readonly record struct MobFiredEvent;

/// <summary>Raised on an item a mob considers using. A handler sets cancelled to skip it.</summary>
[ByRefEvent]
public record struct MobItemCandidateEvent(EntityUid User, bool Cancelled = false);

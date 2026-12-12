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
/// with its own rules of engagement adds hostiles to the first and removes those it won't fight from both. One it
/// keeps track of but won't go after, such as a hostile it may only cover, goes in <paramref name="Held"/>: the mob
/// knows and watches it but never picks it as its hostile.
/// </summary>
[ByRefEvent]
public readonly record struct MobSenseHostilesEvent(List<EntityUid> Hostiles, List<MobKnownHostile> Known, HashSet<EntityUid> Held);

/// <summary>
/// Raised on a mob once numob has put its traits' components on it, so a module can set per-mob values on them, such
/// as a skill's miss chances.
/// </summary>
[ByRefEvent]
public readonly record struct MobTraitsAppliedEvent;

/// <summary>
/// Raised on a mob whose gun is dry, to put it away somewhere of the module's own, such as the equipment slot it was
/// drawn from. With <see cref="Execute"/> false it only asks whether the module could; <see cref="Handled"/> answers.
/// </summary>
[ByRefEvent]
public record struct MobStowGunEvent(EntityUid Gun, bool Execute, bool Handled = false);

/// <summary>Raised on a listener before a report on the net reaches it; cancel when the listener can't receive it, such as a
/// crewman whose headset is off.</summary>
[ByRefEvent]
public record struct MobCommsDeliverEvent(EntityUid Caller, MobCommsKind Kind, bool Cancelled = false);

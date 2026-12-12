using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>
/// Raised on a patrolling mob as it picks its next patrol point, so a module can give the points itself, best first,
/// such as a crewman's round. <see cref="Handled"/> with no points means no patrol now; unhandled, numob picks the
/// area it visited longest ago.
/// </summary>
[ByRefEvent]
public record struct MobPatrolPointsEvent(List<EntityCoordinates> Points, bool Handled = false);

/// <summary>Raised on a mob that set out for a patrol point.</summary>
[ByRefEvent]
public readonly record struct MobPatrolPickedEvent(EntityCoordinates Point);

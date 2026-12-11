namespace Content.Server._WG.NpcCrew.Components;

/// <summary>
/// The chair a pilot or gunner sits in at his console. Chairs he gave up on are rejects in <c>MobErrandSystem</c>.
/// </summary>
[RegisterComponent]
public sealed partial class WGCrewSeatComponent : Component
{
    /// <summary>The chair he buckled himself into at his post.</summary>
    [ViewVariables] public EntityUid? Seat;

    /// <summary>The chair he set out for, until he reaches his console.</summary>
    [ViewVariables] public EntityUid? Walking;

    /// <summary>When he next looks for a chair while standing at his post.</summary>
    [ViewVariables] public TimeSpan NextTry;

    /// <summary>Until when he takes no chair at all, after someone else unbuckled him.</summary>
    [ViewVariables] public TimeSpan SitAgainAfter;
}

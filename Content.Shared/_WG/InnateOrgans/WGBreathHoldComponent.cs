using Content.Shared.Actions;
using Robust.Shared.Prototypes;

namespace Content.Shared._WG.InnateOrgans;

/// <summary>A body with an action to hold its breath, at the cost of stamina.</summary>
[RegisterComponent]
public sealed partial class WGBreathHoldComponent : Component
{
    [DataField]
    public EntProtoId Action = "WGActionHoldBreath";

    [DataField]
    public EntityUid? ActionEntity;

    /// <summary>Whether it is holding its breath now.</summary>
    [ViewVariables]
    public bool Holding;
}

/// <summary>Raised on a body to hold its breath, or let it go.</summary>
public sealed partial class WGHoldBreathActionEvent : InstantActionEvent;

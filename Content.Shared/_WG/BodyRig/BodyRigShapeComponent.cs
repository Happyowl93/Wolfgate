using Content.Shared.Inventory;
using Robust.Shared.GameStates;

namespace Content.Shared._WG.BodyRig;

/// <summary>What the shape of a custom body changes about its wearer: what it is hit in, weighs and can wear.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class BodyRigShapeComponent : Component
{
    /// <summary>The slots it has nothing to wear anything in on.</summary>
    [ViewVariables, AutoNetworkedField]
    public SlotFlags Closed;

    /// <summary>What the radius of its species' fixture was multiplied by; never more than 1, so it fits through doors.</summary>
    [ViewVariables]
    public float Girth = 1f;

    /// <summary>What the density of its species' fixture was multiplied by.</summary>
    [ViewVariables]
    public float Heft = 1f;
}

/// <summary>A tail or segment of a custom body, and the human part whose clothing it wears in each warped slot.</summary>
[RegisterComponent]
public sealed partial class BodyRigWearsComponent : Component
{
    [ViewVariables]
    public BodyRigWear[] Wears = Array.Empty<BodyRigWear>();
}

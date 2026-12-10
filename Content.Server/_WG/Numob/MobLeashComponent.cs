using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>Keeps a mob within a range of the spot it first stood on.</summary>
[RegisterComponent]
public sealed partial class MobLeashComponent : Component
{
    /// <summary>How far from home the mob may go. Zero or less turns the leash off.</summary>
    [DataField]
    public float Range = 20f;

    /// <summary>The mob ignores hostiles outside the leash, even when provoked.</summary>
    [DataField]
    public bool Hard;

    /// <summary>The grid the mob first stood on. Tiles of any other grid are outside the leash.</summary>
    [ViewVariables]
    public EntityUid? HomeGrid;

    /// <summary>Set once, on the grid or map the mob first stood on.</summary>
    [ViewVariables]
    public EntityCoordinates Home = EntityCoordinates.Invalid;
}

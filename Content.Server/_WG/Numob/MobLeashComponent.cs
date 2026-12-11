using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>Keeps a mob within a range of its home: where it first stood, or where a command last sent it.</summary>
[RegisterComponent]
public sealed partial class MobLeashComponent : Component
{
    /// <summary>How far from home the mob may go. Zero or less turns the leash off.</summary>
    [DataField]
    public float Range = 20f;

    /// <summary>The mob ignores hostiles outside the leash, even when provoked.</summary>
    [DataField]
    public bool Hard;

    /// <summary>The grid of <see cref="Home"/>. Tiles of any other grid are outside the leash.</summary>
    [ViewVariables]
    public EntityUid? HomeGrid;

    /// <summary>
    /// Set on the grid or map the mob first stood on, then moved to the point of each move or retreat command it
    /// finishes, and of a hold once it gets there.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates Home = EntityCoordinates.Invalid;
}

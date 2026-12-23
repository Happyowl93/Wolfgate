using Robust.Shared.GameStates;

namespace Content.Shared._WG.InnateOrgans;

/// <summary>
/// Eyes that see worse the brighter it is. Something worn that stops flashes stops that, and their night vision with it.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WGLightBlindEyesComponent : Component
{
    /// <summary>Light the eyes stand before they blur. A lamp overhead gives about 1.</summary>
    [DataField]
    public float Threshold = 1f;

    /// <summary>Blur for each unit of light above that.</summary>
    [DataField]
    public float BlurPerLight = 1f;

    /// <summary>The most blur light gives, out of 6.</summary>
    [DataField]
    public float MaxBlur = 3f;

    /// <summary>Blur on top of that while night vision is on.</summary>
    [DataField]
    public float NightVisionBlur = 1.5f;

    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(1);

    [ViewVariables]
    public float Blur;

    [ViewVariables]
    public TimeSpan NextCheck;
}

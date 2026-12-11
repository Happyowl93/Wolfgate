using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>On a mob holding an armed grenade: where it goes and when it leaves his hand. See <see cref="MobGrenadeSystem"/>.</summary>
[RegisterComponent]
public sealed partial class MobArmedGrenadeComponent : Component
{
    [ViewVariables]
    public EntityUid Grenade;

    /// <summary>The spot it is thrown to.</summary>
    [ViewVariables]
    public EntityCoordinates At;

    /// <summary>The hostile it is meant for.</summary>
    [ViewVariables]
    public EntityUid Target;

    /// <summary>Where the hostile was taken to be, to pick a new spot if the first stops being safe.</summary>
    [ViewVariables]
    public EntityCoordinates TargetPosition;

    /// <summary>The rules it was planned under.</summary>
    [ViewVariables]
    public MobGrenadeRules Rules;

    /// <summary>When he lets go of it, once he has held it for his cook time.</summary>
    [ViewVariables]
    public TimeSpan ThrowTime;

    /// <summary>The item he had ready before he took the grenade, back in his active hand after.</summary>
    [ViewVariables]
    public EntityUid? Regrip;

    /// <summary>Whether that item was wielded, so he takes it in both hands again.</summary>
    [ViewVariables]
    public bool Rewield;
}

using Content.Shared.Whitelist;

namespace Content.Server._WG.Numob;

/// <summary>Lets a mob find, take, use and throw items.</summary>
[RegisterComponent]
public sealed partial class MobItemUseComponent : Component
{
    /// <summary>How far the mob looks for items on the floor.</summary>
    [DataField]
    public float SearchRange = 6f;

    /// <summary>How long before a failed item search is tried again.</summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(1.5);

    /// <summary>How long the mob skips an item it failed to take or use.</summary>
    [DataField]
    public TimeSpan RejectTime = TimeSpan.FromSeconds(20);

    /// <summary>How long after a throw no mob throws at the same target.</summary>
    [DataField]
    public TimeSpan ThrowCooldown = TimeSpan.FromSeconds(10);

    /// <summary>Item searches that found nothing, with when each may be tried again.</summary>
    [ViewVariables]
    public Dictionary<EntityWhitelist, TimeSpan> FailedSearches = new();

    /// <summary>The item the mob last failed to take or use.</summary>
    [ViewVariables]
    public EntityUid? Rejected;

    /// <summary>The mob skips <see cref="Rejected"/> until this time.</summary>
    [ViewVariables]
    public TimeSpan RejectedUntil;
}

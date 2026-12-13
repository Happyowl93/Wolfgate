using Content.Shared.Whitelist;

namespace Content.Server._WG.Numob;

/// <summary>Lets a mob find, take, use and throw items.</summary>
[RegisterComponent]
public sealed partial class MobItemUseComponent : Component
{
    /// <summary>How far the mob looks for items on the floor.</summary>
    [DataField]
    public float SearchRange = 6f;

    /// <summary>How far the mob goes to a supply point on its home grid, or 0 to never use one.</summary>
    [DataField]
    public float SupplyRange = 30f;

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

    /// <summary>Items the mob failed to take or use, each with the time it skips them until.</summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> Rejected = new();

    /// <summary>How many times in a row the mob sets off for the same item before it skips it for a while.</summary>
    [DataField]
    public int SeekTries = 3;

    /// <summary>How long the mob skips an item, or the supply point holding it, that it could not get to.</summary>
    [DataField]
    public TimeSpan SeekRejectTime = TimeSpan.FromSeconds(120);

    /// <summary>The item the mob last set off for, and how many times in a row.</summary>
    [ViewVariables]
    public EntityUid? Seeking;

    [ViewVariables]
    public int SeekCount;

    /// <summary>How close to an item a route must end for the item to count as reachable.</summary>
    [DataField]
    public float ReachRange = 1.5f;

    /// <summary>How long a route found to an item is trusted before it is checked again.</summary>
    [DataField]
    public TimeSpan ReachCheckTime = TimeSpan.FromSeconds(10);

    /// <summary>The item the mob last found a route to, and until when that holds.</summary>
    [ViewVariables]
    public EntityUid? Reached;

    [ViewVariables]
    public TimeSpan ReachedUntil;
}

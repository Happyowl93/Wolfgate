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
}

/// <summary>Where an item search looks, checked in this order.</summary>
[Flags]
public enum MobItemSources : byte
{
    None = 0,

    /// <summary>The mob's hands.</summary>
    Held = 1 << 0,

    /// <summary>What the mob wears, and bags in it two levels deep.</summary>
    Worn = 1 << 1,

    /// <summary>The nearest loose item in sight, within the mob's search range. Needs <see cref="MobItemUseComponent"/>.</summary>
    Ground = 1 << 2,

    Carried = Held | Worn,
    All = Held | Worn | Ground,
}

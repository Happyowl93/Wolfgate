using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>Lets a mob find, take, use and throw items.</summary>
[RegisterComponent]
public sealed partial class MobItemUseComponent : Component
{
    /// <summary>Damage fractions at which to treat in contact, or when not under fire.</summary>
    [DataField] public float CombatTreatment = 0.35f;
    [DataField] public float SafeTreatment = 0.2f;

    /// <summary>How far the mob looks for items on the floor.</summary>
    [DataField]
    public float SearchRange = 6f;

    /// <summary>How long before a failed item search is tried again.</summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(1.5);

    /// <summary>How long the mob skips an item it failed to take or use.</summary>
    [DataField]
    public TimeSpan RejectTime = TimeSpan.FromSeconds(20);

    /// <summary>Whether the mob treats its own wounds in a fight, with medicine it carries or finds.</summary>
    [DataField]
    public bool Treats = true;

    /// <summary>The least time from one treatment of its own wounds to the next.</summary>
    [DataField]
    public TimeSpan TreatGap;

    /// <summary>Whether the mob treats its own wounds out of a fight, with medicine it carries.</summary>
    [DataField]
    public bool TreatsCalm;

    /// <summary>The least time from one treatment of its own wounds out of a fight to the next.</summary>
    [DataField]
    public TimeSpan CalmTreatGap = TimeSpan.FromSeconds(8);

    /// <summary>
    /// A cheat for mobs whose balance counts on healing for free: out of a fight, with no medicine of its own that
    /// helps, the mob is treated with the first of these that heals its wounds, from supplies kept off the map.
    /// </summary>
    [DataField]
    public List<EntProtoId> ConjureTreatment = new();

    /// <summary>When the mob may next treat its own wounds.</summary>
    [ViewVariables]
    public TimeSpan NextTreat;

    /// <summary>When the mob may next treat its own wounds out of a fight.</summary>
    [ViewVariables]
    public TimeSpan NextCalmTreat;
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

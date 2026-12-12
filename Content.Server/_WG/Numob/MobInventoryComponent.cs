using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>Arms a mob from its loot or weapon kit and handles its ammo, spares and reloads.</summary>
[RegisterComponent]
public sealed partial class MobInventoryComponent : Component
{
    /// <summary>The slots searched in order for the worn item that names the mob's weapon kit.</summary>
    [DataField]
    public List<string> MarkerSlots = new() { "gloves", "neck" };

    /// <summary>Slots that hold spare magazines, in order.</summary>
    [DataField]
    public List<string> SpareSlots = new() { "pocket1", "pocket2" };

    /// <summary>Names of the built-in gun components removed while the mob holds a weapon.</summary>
    [DataField]
    public List<string> Remove = new();

    /// <summary>Worn slots whose loot bundles are rolled into the mob's loot.</summary>
    [DataField]
    public List<string> LootSlots = new();

    /// <summary>Bag spawned into each slot, holding the loot rolled for that slot if any.</summary>
    [DataField]
    public Dictionary<string, EntProtoId> Bags = new();

    /// <summary>Worn slots whose storage takes spares and the sidearm, after the bags made from loot bundles.</summary>
    [DataField]
    public List<string> StowSlots = new() { "back", "belt" };

    /// <summary>Guns in the mob's loot that it never takes in hand.</summary>
    [DataField]
    public List<EntProtoId> SkipGuns = new();

    /// <summary>Spare magazines given with a gun taken from the mob's loot.</summary>
    [DataField]
    public int MagazineSpares = 2;

    /// <summary>Spare loose rounds given with a gun from the mob's loot that is loaded round by round.</summary>
    [DataField]
    public int RoundSpares = 8;

    /// <summary>Time a reload takes.</summary>
    [DataField]
    public TimeSpan ReloadTime = TimeSpan.FromSeconds(1.5);

    /// <summary>Time each loose round takes to load.</summary>
    [DataField]
    public TimeSpan RoundTime = TimeSpan.FromSeconds(0.4);

    /// <summary>How close ammo or an ammo box must be for the mob to use it.</summary>
    [DataField]
    public float Reach = 1.5f;

    /// <summary>
    /// Never runs dry: an empty gun with no ammo found is filled back up where it stands, its own store or the magazine
    /// in it, after the usual reload time.
    /// </summary>
    [DataField]
    public bool Bottomless;

    /// <summary>Share of the magazine at or below which the mob reloads early, or 0 to never.</summary>
    [DataField]
    public float EarlyReload;

    /// <summary>Early reload share used while the mob's line of fire is blocked.</summary>
    [DataField]
    public float BlockedReload = 0.75f;

    /// <summary>Seconds with an empty gun after which the mob reloads whatever its position.</summary>
    [DataField]
    public float ReloadAnyway = 2.5f;

    /// <summary>
    /// Equipment slots the mob draws a weapon from and holsters it back into, the preferred one first: a gun there
    /// beats a gun elsewhere. Empty for a mob that only fights with what it holds.
    /// </summary>
    [DataField]
    public List<string> DrawSlots = new();

    /// <summary>An unarmed mob looks for a gun before a melee weapon, even one that never had a gun.</summary>
    [DataField]
    public bool PrefersGuns;

    /// <summary>The weapon the mob drew and holds, until it is holstered or leaves its hands.</summary>
    [ViewVariables]
    public EntityUid? Drawn;

    /// <summary>The slot <see cref="Drawn"/> came from, or null for a weapon drawn where it was held.</summary>
    [ViewVariables]
    public string? HolsterSlot;

    /// <summary>When the held gun ran empty, or zero while it has rounds.</summary>
    [ViewVariables]
    public TimeSpan EmptySince;

    /// <summary>The weapon kit the mob was armed from.</summary>
    [ViewVariables]
    public ProtoId<MobWeaponKitPrototype>? Kit;

    /// <summary>True once the mob holds a weapon from its loot or its kit.</summary>
    [ViewVariables]
    public bool Armed;

    /// <summary>True when the held weapon is a gun.</summary>
    [ViewVariables]
    public bool Gunner;

    /// <summary>True once the current reload has loaded the gun.</summary>
    [ViewVariables]
    public bool Loaded;

    /// <summary>When the current reload or loose round finishes.</summary>
    [ViewVariables]
    public TimeSpan ReloadAt;

    /// <summary>When the mob next checks whether an ally is reloading.</summary>
    [ViewVariables]
    public TimeSpan NextEarlyCheck;

    /// <summary>True when no ally was reloading at the last check.</summary>
    [ViewVariables]
    public bool EarlyClear;

    /// <summary>Items that did not fit anywhere, spawned when the mob is downed or dies.</summary>
    [ViewVariables]
    public List<EntProtoId> Overflow = new();
}

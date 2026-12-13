using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>A set of components merged onto a mob when it gets numob.</summary>
[Prototype]
public sealed partial class MobTraitPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Where the trait sits in the merge order.</summary>
    [DataField(required: true)]
    public MobTraitLayer Layer;

    // NumobSystem reads these from the raw prototype YAML, so it can merge fields across traits.
    /// <summary>The components the trait adds or changes.</summary>
    [DataField]
    public ComponentRegistry Components = new();
}

/// <summary>Where a trait sits in the merge order. Later layers override earlier ones.</summary>
public enum MobTraitLayer : byte
{
    /// <summary>What kind of body the mob has. One per mob, the last listed wins.</summary>
    Body,

    /// <summary>How the mob fights. One per mob, the last listed wins.</summary>
    Doctrine,

    /// <summary>An extra behaviour. A mob can have several.</summary>
    Ability,

    /// <summary>Changes only components the mob has from its prototype or earlier traits. Several allowed.</summary>
    Tuning,
}

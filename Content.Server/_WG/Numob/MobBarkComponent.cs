using Content.Shared.Dataset;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Server._WG.Numob;

/// <summary>Lets a mob call out lines on combat events, with an ally replying.</summary>
[RegisterComponent]
public sealed partial class MobBarkComponent : Component
{
    /// <summary>Datasets per event. A trait setting some events keeps the rest from the trait below it.</summary>
    [DataField, AlwaysPushInheritance]
    public Dictionary<MobBarkKind, MobBarkLines> Lines = new();

    /// <summary>Shortest time between two barks from this mob, unless the bark is urgent.</summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(6);

    /// <summary>How long a bark kind stays quiet on the mob's grid once any mob there says it.</summary>
    [DataField]
    public TimeSpan KindCooldown = TimeSpan.FromSeconds(4);

    /// <summary>Least seconds before an ally replies.</summary>
    [DataField]
    public float ReplyDelayMin = 0.8f;

    /// <summary>Most seconds before an ally replies.</summary>
    [DataField]
    public float ReplyDelayMax = 1.2f;

    /// <summary>Share of the damage to incapacitation above which a hit makes the mob bark.</summary>
    [DataField]
    public float HurtAbove = 0.5f;

    /// <summary>Keeps barks out of the chat box and the admin log.</summary>
    [DataField]
    public bool HideChat = true;

    /// <summary>Earliest time of this mob's next bark that is not urgent.</summary>
    [ViewVariables]
    public TimeSpan NextBark;
}

/// <summary>The lines and timing for one bark kind.</summary>
[DataDefinition]
public sealed partial class MobBarkLines
{
    /// <summary>Lines the mob says.</summary>
    [DataField(required: true)]
    public ProtoId<LocalizedDatasetPrototype> Call;

    /// <summary>Lines the nearest ally says back.</summary>
    [DataField]
    public ProtoId<LocalizedDatasetPrototype>? Reply;

    /// <summary>Replaces the component's kind cooldown for this kind.</summary>
    [DataField]
    public TimeSpan? Cooldown;

    /// <summary>Skips the mob's own bark cooldown.</summary>
    [DataField]
    public bool Urgent;
}

/// <summary>The events a mob barks on.</summary>
public enum MobBarkKind : byte
{
    Contact,
    Lost,
    Rushed,
    Gun,
    ManDown,
    LastStanding,
    FallBack,
    Flee,
    Hit,
    Grenade,
    Flank,
    NoCover,
    Reload,
    Search,
    Clear,
    LeaderDown,
    Rally,
    Dry,
}

using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Server._WG.Numob;

/// <summary>Lets a mob call out lines on combat events, with an ally replying.</summary>
[RegisterComponent]
public sealed partial class MobBarkComponent : Component
{
    /// <summary>Bark sets (`barks/&lt;set&gt;.ftl`), the first with lines for an event is used. None means silent.</summary>
    [DataField]
    public List<string> Sets = new();

    /// <summary>Timing per event. A trait setting some events keeps the rest from the trait below it.</summary>
    [DataField, AlwaysPushInheritance]
    public Dictionary<MobBarkKind, MobBarkEvent> Events = new();

    /// <summary>Shortest time between two barks from this mob, unless the bark is urgent.</summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(6);

    /// <summary>How long a bark kind stays quiet for the mob's side (its group) once any mob of it says it.</summary>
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

    /// <summary>Earliest time of this mob's next bark that is not urgent, its replies included.</summary>
    [ViewVariables]
    public TimeSpan NextBark;
}

/// <summary>The timing for one bark kind.</summary>
[DataDefinition]
public sealed partial class MobBarkEvent
{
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
    Surrender,
    GroupSurrender,
    Rout,
    LastStand,
    Surrendered,
    Radio,
}

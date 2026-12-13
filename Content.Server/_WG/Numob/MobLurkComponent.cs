using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>Makes the mob stay out of a hostile's sight until something makes it commit to the fight.</summary>
[RegisterComponent]
public sealed partial class MobLurkComponent : Component
{
    /// <summary>The mob commits when it or a living member of its group is this close to the target.</summary>
    [DataField]
    public float Range = 5f;

    /// <summary>The mob starts lurking once the target is this close.</summary>
    [DataField]
    public float Notice = 12f;

    /// <summary>Longest lurk before the mob commits. A hit also makes it commit for this long.</summary>
    [DataField]
    public TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>The mob commits when it senses more allies than this.</summary>
    [DataField]
    public int MaxAllies;

    /// <summary>
    /// With more than one hostile known, the mob lets the first come close and commits when a second one does.
    /// </summary>
    [DataField]
    public bool LetPass;

    /// <summary>Whether the target has come within notice range.</summary>
    [ViewVariables]
    public bool Aware;

    /// <summary>When the mob became aware or last committed.</summary>
    [ViewVariables]
    public TimeSpan Since;

    /// <summary>The mob has committed to the fight and no longer lurks.</summary>
    [ViewVariables]
    public bool Committed;

    /// <summary>Result of the last check: the mob is lurking.</summary>
    [ViewVariables]
    public bool Lurking;

    /// <summary>Where the hostile or the contact alert was.</summary>
    [ViewVariables]
    public EntityCoordinates Target = EntityCoordinates.Invalid;

    /// <summary>A hit keeps the mob committed until this time.</summary>
    [ViewVariables]
    public TimeSpan HurtUntil;

    /// <summary>When the mob is next checked.</summary>
    [ViewVariables]
    public TimeSpan NextCheck;
}

/// <summary>Why a lurking mob committed, for the decision log.</summary>
public enum MobLurkCommit : byte
{
    None,
    Close,
    Allies,
    Time,
    Hurt,
    NoPath,
}

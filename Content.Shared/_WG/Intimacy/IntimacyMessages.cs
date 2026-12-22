using Content.Shared._WG.Genitals;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._WG.Intimacy;

/// <summary>Panel sections, in display order.</summary>
public enum IntimacyGroup : byte
{
    Affection, Touch, Intimate, Internal,
}

/// <summary>Access required on one participant, relative to the action initiator.</summary>
public enum ContactSite : byte
{
    None, Mouth, Chest, Groin, Penis, Vagina, Rear,
}

/// <summary>A selectable action and its server-side requirements.</summary>
[Prototype("wgIntimacyAction")]
public sealed partial class IntimacyActionPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Label for the action and its confirmation.</summary>
    [DataField(required: true)]
    public LocId Name;

    /// <summary>Arousal gained each second by each participant.</summary>
    [DataField]
    public int Gain;

    /// <summary>Panel section.</summary>
    [DataField]
    public IntimacyGroup Group;

    /// <summary>Access needed on the player offering the action.</summary>
    [DataField]
    public ContactSite Source;

    /// <summary>Access needed on the other player.</summary>
    [DataField]
    public ContactSite Target;

    /// <summary>Restricts internal outcomes to the accepted route and direction.</summary>
    [DataField]
    public ConceptionRoute Route;

    /// <summary>Enables climax for participants with accessible anatomy.</summary>
    [DataField]
    public bool Intimate;

    /// <summary>Whether to offer this action alone.</summary>
    [DataField]
    public bool Solo;
}

/// <summary>One command applies to the displayed server revision only.</summary>
[Serializable, NetSerializable]
public enum IntimacyCommand : byte
{
    Accept, End, Propose, Stop, Climax, RequestPregnancy, ClearPregnancy,
    RequestInternal, RequestExternal, Wipe, ReleaseFluid, Spill,
}

/// <summary>Only the server selects the participants and the pending proposal.</summary>
[Serializable, NetSerializable]
public sealed class IntimacyRequest(int revision, IntimacyCommand command, string? action = null,
    ConceptionRoute route = ConceptionRoute.None) : EntityEventArgs
{
    public readonly int Revision = revision;
    public readonly IntimacyCommand Command = command;
    public readonly string? Action = action;
    public readonly ConceptionRoute Route = route;
}

/// <summary>Phases of a private session as seen by one participant.</summary>
[Serializable, NetSerializable]
public enum IntimacyPhase : byte
{
    Closed, Invitation, Idle, Proposal, Active, Pregnancy, Internal, External, Attached,
}

/// <summary>Private snapshot sent only to the participant whose controls it describes.</summary>
[Serializable, NetSerializable]
public sealed class IntimacyView : EntityEventArgs
{
    public int Revision;
    public IntimacyPhase Phase;
    public string Partner = string.Empty;
    public bool Solo;
    public bool CanAccept;
    public bool PartnerInitiated;
    public string? Action;
    public string[] Choices = Array.Empty<string>();
    public byte Arousal;
    public bool CanClimax;
    public bool CanRequestPregnancy;
    public bool CanRequestInternal;
    public bool CanRequestExternal;
    public bool DepositsFluid;
    public int KnotSeconds;
    public int ExternalUnits;
    public int InternalUnits;
    public ConceptionRoute Routes;
    public int Chance;
    public int OfferedEggs;
    public int EggDelayMinutes;
    public int EggIntervalSeconds;
    public int EggsRemaining;
    public int NextEggSeconds;
    public int PregnancyStage;
    public string? Notice;
}

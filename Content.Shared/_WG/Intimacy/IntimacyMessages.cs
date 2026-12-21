using Content.Shared._WG.Genitals;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._WG.Intimacy;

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

    /// <summary>Requires accessible anatomy on both participants.</summary>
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
    Closed, Invitation, Idle, Proposal, Active, Pregnancy,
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
    public string? Action;
    public string[] Choices = Array.Empty<string>();
    public byte Arousal;
    public bool CanClimax;
    public bool CanRequestPregnancy;
    public ConceptionRoute Routes;
    public int Chance;
    public int PregnancyStage;
    public string? Notice;
}

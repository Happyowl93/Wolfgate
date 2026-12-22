using Content.Shared._WG.Genitals;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._WG.Intimacy;

/// <summary>Panel sections, in display order.</summary>
[Serializable, NetSerializable]
public enum IntimacyGroup : byte
{
    Affection, Touch, Intimate, Internal,
}

/// <summary>Frequency of an accepted action's effects.</summary>
[Serializable, NetSerializable]
public enum InteractionPace : byte
{
    Steady, Slow, Quick,
}

/// <summary>Strength of each effect, independent of the action frequency.</summary>
[Serializable, NetSerializable]
public enum InteractionIntensity : byte
{
    Normal, Gentle, Strong,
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

    /// <summary>Shared by the preview and the server tick. Neutral actions stay neutral.</summary>
    public int GainAt(InteractionIntensity intensity)
    {
        if (Gain == 0)
            return 0;

        return intensity switch
        {
            InteractionIntensity.Gentle => Math.Max(1, Gain - 1),
            InteractionIntensity.Strong => Gain + 1,
            _ => Gain,
        };
    }

    /// <summary>Keep these periods aligned with the server's 200 ms interaction checks.</summary>
    public static int PeriodMs(InteractionPace pace) => pace switch
    {
        InteractionPace.Slow => 2000,
        InteractionPace.Quick => 800,
        _ => 1000,
    };
}

/// <summary>One command applies to the displayed server revision only.</summary>
[Serializable, NetSerializable]
public enum IntimacyCommand : byte
{
    Accept, End, Propose, Stop, Climax, RequestPregnancy, ClearPregnancy,
    RequestInternal, RequestExternal, Wipe, ReleaseFluid, Spill, ToggleBoundary, Position, FillVessel,
}

/// <summary>Self-directed transitions. Furniture is selected and checked on the server.</summary>
[Serializable, NetSerializable]
public enum PositionChange : byte
{
    Stand, Lie, Sit, Bed, Table, Leave, Recline,
}

/// <summary>Visible posture during an accepted session.</summary>
[Serializable, NetSerializable]
public enum InteractionPosture : byte
{
    Standing, Lying, Seated, Reclining, Elevated,
}

/// <summary>Only the server selects the participants and the pending proposal.</summary>
[Serializable, NetSerializable]
public sealed class IntimacyRequest(int revision, IntimacyCommand command, string? action = null,
    ConceptionRoute route = ConceptionRoute.None, InteractionPace pace = InteractionPace.Steady,
    InteractionIntensity intensity = InteractionIntensity.Normal, IntimacyGroup group = IntimacyGroup.Affection,
    PositionChange position = PositionChange.Stand, GenitalSlotFlags focus = GenitalSlotFlags.None,
    GenitalSlotFlags partnerFocus = GenitalSlotFlags.None, NetEntity vessel = default) : EntityEventArgs
{
    public readonly int Revision = revision;
    public readonly IntimacyCommand Command = command;
    public readonly string? Action = action;
    public readonly ConceptionRoute Route = route;
    public readonly InteractionPace Pace = pace;
    public readonly InteractionIntensity Intensity = intensity;
    public readonly IntimacyGroup Group = group;
    public readonly PositionChange Position = position;
    public readonly GenitalSlotFlags Focus = focus;
    public readonly GenitalSlotFlags PartnerFocus = partnerFocus;
    public readonly NetEntity Vessel = vessel;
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
    public int Stamina = -1;
    public int RecoverySeconds;
    public InteractionIntensity PreferredIntensity;
    public int Sensitivity = 100;
    public int Reserve;
    public int Capacity = -1;
    public InteractionPosture? Posture;
    public InteractionPosture PartnerPosture;
    public PositionChange[] Positions = Array.Empty<PositionChange>();
    public NetEntity Self;
    public NetEntity PartnerBody;
    public TimeSpan Started;
    public float SecondsLeft;
    public float OfferDelay;
    public InteractionPace Pace;
    public InteractionIntensity Intensity;
    public IntimacyGroup[] Blocked = Array.Empty<IntimacyGroup>();
    public bool CanClimax;
    public bool CanRequestPregnancy;
    public bool CanRequestInternal;
    public GenitalSlotFlags Focus;
    public GenitalSlotFlags PartnerFocus;
    public ConceptionRoute FinishRoutes;
    public ConceptionRoute OfferedRoute;
    public ConceptionRoute RetainedRoutes;
    public InteractionVessel[] Vessels = Array.Empty<InteractionVessel>();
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

/// <summary>One open, reachable refillable item.</summary>
[Serializable, NetSerializable]
public readonly record struct InteractionVessel(NetEntity Id, string Name, int Units);

/// <summary>Short-lived world effects, without action or physiology details.</summary>
[Serializable, NetSerializable]
public enum InteractionEffect : byte
{
    Start, Beat, Finish, Pour, Release, Spill,
}

/// <summary>Sent only to eligible participants and nearby opted-in viewers.</summary>
[Serializable, NetSerializable]
public sealed class InteractionCue(NetEntity from, NetEntity to, InteractionEffect effect) : EntityEventArgs
{
    public readonly NetEntity From = from;
    public readonly NetEntity To = to;
    public readonly InteractionEffect Effect = effect;
}

using Content.Shared._WG.Genitals;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._WG.Intimacy;

/// <summary>Panel sections, in display order.</summary>
[Serializable, NetSerializable]
public enum IntimacyGroup : byte
{
    Affection, Touch, Intimate, Internal, Aftercare,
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
    None, Mouth, Chest, Groin, Penis, Vagina, Rear, Ears, Tail, Wings,
    Horns, Antennae, Fur, Scales, Feathers, Fins, Mandibles, Slime, Synthetic,
}

/// <summary>Motion and sound family shared by related actions.</summary>
[Serializable, NetSerializable]
public enum InteractionStyle : byte
{
    Hold, Kiss, Stroke, Massage, Rock, Glide, Tap, Pulse, Buzz, Chime,
}

/// <summary>Extra conditions checked on discovery, acceptance and each tick.</summary>
public enum InteractionPose : byte
{
    Any, Seated, Resting, Standing, Elevated, SeatedPartner, RestingPartner,
}

/// <summary>Gear required by an interaction or requested from the personal crafting menu.</summary>
[Serializable, NetSerializable]
public enum InteractionGear : byte
{
    None, Wand, Beads, Brush, Belt, Key, Bell,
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

    /// <summary>Optional different gain for the initiator of a paired action.</summary>
    [DataField] public int? LeadGain;

    /// <summary>Base duration in 200 ms steps.</summary>
    [DataField] public int Ticks = 5;

    /// <summary>Stamina spent by the person performing the action.</summary>
    [DataField] public int Effort;

    /// <summary>Stamina spent by the receiving participant.</summary>
    [DataField] public int PartnerEffort;

    /// <summary>Family driving the movement, sounds and private reaction text.</summary>
    [DataField] public InteractionStyle Style;

    /// <summary>Required posture relative to the proposer.</summary>
    [DataField] public InteractionPose Pose;

    /// <summary>A required paired stance, also shown before acceptance.</summary>
    [DataField] public PairPose Stance;

    /// <summary>Require the extended species interaction flag.</summary>
    [DataField] public bool SpeciesAction;

    /// <summary>Held tool or worn accessory needed to perform this action.</summary>
    [DataField] public InteractionGear Gear;

    /// <summary>The recipient supplies the penetrating organ on a reversed action.</summary>
    [DataField] public bool Reverse;

    /// <summary>Whether this particular action supports attachment.</summary>
    [DataField] public bool Knot;

    /// <summary>Select a sound independently of movement. A shared pose does not imply the same contact.</summary>
    public InteractionSound Sound => this switch
    {
        { Style: InteractionStyle.Buzz } or { Gear: InteractionGear.Brush } => InteractionSound.Default,
        { Route: ConceptionRoute.Oral } => InteractionSound.Oral,
        { Route: not ConceptionRoute.None } => InteractionSound.Inner,
        { Source: ContactSite.Mouth, Group: IntimacyGroup.Intimate } => InteractionSound.Oral,
        { Style: InteractionStyle.Kiss } => InteractionSound.Kiss,
        { Group: IntimacyGroup.Internal, Style: InteractionStyle.Pulse } => InteractionSound.Pulse,
        { Group: IntimacyGroup.Intimate, Source: ContactSite.None, Target: ContactSite.Groin
            or ContactSite.Penis or ContactSite.Vagina } => InteractionSound.Manual,
        { Group: IntimacyGroup.Intimate, Source: ContactSite.Groin or ContactSite.Penis
            or ContactSite.Vagina } => InteractionSound.Outer,
        _ => InteractionSound.Default,
    };

    /// <summary>Apply a consistent intensity multiplier to both roles.</summary>
    public float Cost(InteractionIntensity intensity, bool recipient)
    {
        var effort = recipient ? PartnerEffort : Effort;
        return effort * (intensity == InteractionIntensity.Gentle ? 0.5f :
            intensity == InteractionIntensity.Strong ? 1.5f : 1f);
    }

    /// <summary>Round to whole server checks so the preview and the simulation agree.</summary>
    public int Interval(InteractionPace pace) => Math.Max(2, (Ticks * PeriodMs(pace) + 500) / 1000) * 200;

    /// <summary>Shared by the preview and the server tick. Neutral actions stay neutral.</summary>
    public int GainAt(InteractionIntensity intensity, bool lead = false)
    {
        var gain = lead ? LeadGain ?? Gain : Gain;
        if (gain == 0)
            return 0;

        return intensity switch
        {
            InteractionIntensity.Gentle => Math.Max(1, gain - 1),
            InteractionIntensity.Strong => gain + 1,
            _ => gain,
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
    Tune, AcceptTune, RejectTune, Discreet, ToggleKnot, RequestFace, Craft, Lock, Unlock, UnlockPartner, SafetyRelease,
    AttachedTouch, AttachedRest, SelfFace, Pause, Resume, Arrange, AgreePose, RejectPose, FinishOnFloor,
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
    GenitalSlotFlags partnerFocus = GenitalSlotFlags.None, NetEntity vessel = default,
    InteractionGear gear = InteractionGear.None, PairPose stance = PairPose.Free, bool embrace = false) : EntityEventArgs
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
    public readonly InteractionGear Gear = gear;
    public readonly PairPose Stance = stance;
    public readonly bool Embrace = embrace;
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
    public bool Discreet;
    public bool MineDiscreet;
    public bool CanTune;
    public bool TuneOffered;
    public bool MyTune;
    public InteractionPace ProposedPace;
    public InteractionIntensity ProposedIntensity;
    public bool CanSwitchKnot;
    public bool SkipKnot;
    public bool AttachedTouch;
    public bool MutualTouch;
    public bool Face;
    public int FaceUnits;
    public bool Dried;
    public bool Leaking;
    public bool Equipment;
    public bool WornBelt;
    public bool LockedBelt;
    public bool HoldingKey;
    public bool HoldingMaterial;
    public bool CanUnlockPartner;
    public int IntervalMs = 1000;
    public bool Continuity;
    public bool Paused;
    public bool MyPause;
    public bool Embrace;
    public PairPose Stance;
    public PairPose[] Stances = Array.Empty<PairPose>();
    public PairPose? ProposedStance;
    public bool ProposedEmbrace;
    public bool MyPose;
    public bool AllowEmbrace;
    public MotionState Motion;
    public MotionState PartnerMotion;
    public bool Reactions;
    public GenitalSlotFlags NextFocus;
    public GenitalSlotFlags NextPartnerFocus;
    public bool CanRequestPregnancy;
    public bool CanRequestInternal;
    public GenitalSlotFlags Focus;
    public GenitalSlotFlags PartnerFocus;
    public ConceptionRoute FinishRoutes;
    public ConceptionRoute OfferedRoute;
    public ConceptionRoute RetainedRoutes;
    public InteractionVessel[] Vessels = Array.Empty<InteractionVessel>();
    public bool CanRequestExternal;
    public NetEntity Furniture;
    public bool CanRequestFace;
    public bool CanSelfFace;
    public int FloorUnits;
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
    public string? PartnerEmote;
}

/// <summary>One open, reachable refillable item.</summary>
[Serializable, NetSerializable]
public readonly record struct InteractionVessel(NetEntity Id, string Name, int Units);

/// <summary>Short-lived world effects, without action or physiology details.</summary>
[Serializable, NetSerializable]
public enum InteractionEffect : byte
{
    Start, Beat, Finish, Pour, Release, Spill, Stop, Tie, Untie,
}

/// <summary>Sound family for one cue. No action IDs, names or stored settings are broadcast.</summary>
[Serializable, NetSerializable]
public enum InteractionSound : byte
{
    Default, Kiss, Manual, Pulse, Outer, Inner, Oral, InternalFinish, OralFinish,
}

/// <summary>Optional environmental layer for a beat.</summary>
[Serializable, NetSerializable]
public enum InteractionSurface : byte
{
    None, Seat, Bed, Table, Floor,
}

/// <summary>Sent only to eligible participants and nearby opted-in viewers.</summary>
[Serializable, NetSerializable]
public sealed class InteractionCue(NetEntity from, NetEntity to, InteractionEffect effect,
    InteractionStyle style = InteractionStyle.Hold, InteractionIntensity intensity = InteractionIntensity.Normal,
    int voice = 0, InteractionSurface surface = InteractionSurface.None, bool bell = false, int bursts = 1, bool face = false,
    bool clear = false, InteractionSound sound = InteractionSound.Default,
    SpeciesReaction species = SpeciesReaction.None, bool water = false) : EntityEventArgs
{
    public readonly NetEntity From = from;
    public readonly NetEntity To = to;
    public readonly InteractionEffect Effect = effect;
    public readonly InteractionStyle Style = style;
    public readonly InteractionIntensity Intensity = intensity;
    public readonly int Voice = voice;
    public readonly InteractionSurface Surface = surface;
    public readonly InteractionSound Sound = sound;
    public readonly SpeciesReaction Species = species;
    public readonly bool Water = water;
    public readonly bool Bell = bell;
    public readonly int Bursts = bursts;
    public readonly bool Face = face;
    public readonly bool Clear = clear;
}

/// <summary>Short-lived residue rendering hint, with no volumes or private routes.</summary>
[Serializable, NetSerializable]
public sealed class InteractionResidue(NetEntity body, bool skin, bool face, bool dry, bool clear) : EntityEventArgs
{
    public readonly NetEntity Body = body;
    public readonly bool Skin = skin;
    public readonly bool Face = face;
    public readonly bool Dry = dry;
    public readonly bool Clear = clear;
}

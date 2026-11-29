using Robust.Shared.Serialization;

namespace Content.Shared._WG.BodyRig;

/// <summary>Which body part a part is in play: what surgery, wounds and clothing rules see. None is decoration.</summary>
[Serializable, NetSerializable]
public enum BodyRigKind : byte
{
    None,
    Torso,
    Head,
    Arm,
    Hand,
    Leg,
    Foot,
    Tail,

    /// <summary>A large part that is neither a limb nor the torso: hurt and lost by itself, with no organs.</summary>
    Segment,
}

/// <summary>What a part does in play besides being a body part.</summary>
[Flags, Serializable, NetSerializable]
public enum BodyRigAbility : byte
{
    None = 0,

    /// <summary>Holds items: the part is a hand. Always on for a hand.</summary>
    Holds = 1,

    /// <summary>Carries the body: it counts as a leg for standing and speed. Always on for a leg.</summary>
    Moves = 2,
}

/// <summary>Which side a part is on; a holding part's side picks the hand it becomes.</summary>
[Serializable, NetSerializable]
public enum BodyRigSide : byte
{
    Middle,
    Left,
    Right,
}

/// <summary>Where a part draws: behind everything, as the body under clothing, or over clothing.</summary>
[Serializable, NetSerializable]
public enum BodyRigDepth : byte
{
    Behind,
    Body,
    Front,
}

/// <summary>
/// The human part whose clothing a part wears, in the order the human base layers draw. None wears nothing and cuts
/// clothing away where it lies; Under wears nothing either, but clothing goes over it as if it weren't there. Wrap
/// wears the cloth of a garment's legs laid along the part, where the garment has legs.
/// </summary>
[Serializable, NetSerializable]
public enum BodyRigWear : byte
{
    None,
    Torso,
    Head,
    RArm,
    LArm,
    RLeg,
    LLeg,
    LFoot,
    RFoot,
    LHand,
    RHand,
    Under,
    Wrap,
}

/// <summary>The wearer's colour that a part's art is multiplied by, as species parts are.</summary>
[Serializable, NetSerializable]
public enum BodyRigTint : byte
{
    None,
    Skin,
    Eyes,
}

/// <summary>Where a rigid clothing slot, the hair or a held item sits on a body.</summary>
[Serializable, NetSerializable]
public enum BodyRigAnchorSlot : byte
{
    Hair,
    Head,
    Eyes,
    Mask,
    Ears,
    Neck,
    Back,
    Belt,
    Id,
    SuitStorage,
    /// <summary>A held item, for the hand part named by <see cref="BodyRigAnchor.Part"/>.</summary>
    Hand,

    /// <summary>The gear mount of the part named by <see cref="BodyRigAnchor.Part"/>.</summary>
    Mount,
}

/// <summary>
/// A player-made body: parts of any number and shape on a 32 or 64 pixel canvas, each with art for four facings,
/// what it is in play and whose clothing it wears; and where rigid clothing sits. Stored once under a hash.
/// </summary>
[Serializable, NetSerializable]
public sealed class BodyRigData
{
    /// <summary>Width and height of one facing, 32 or 64.</summary>
    public int Canvas = BodyRigRules.FrameSize;

    /// <summary>Where the 32x32 human frame's top left corner sits in the canvas. Its centre is the entity's position.</summary>
    public int FrameX;

    public int FrameY;

    public List<BodyRigPart> Parts = new();

    public List<BodyRigAnchor> Anchors = new();

    /// <summary>What the body does while something happens to it: a walk at most, and any poses and loops.</summary>
    public List<BodyRigAnimation> Animations = new();

    public BodyRigData Clone()
    {
        var clone = new BodyRigData { Canvas = Canvas, FrameX = FrameX, FrameY = FrameY };
        foreach (var part in Parts)
        {
            clone.Parts.Add(part.Clone());
        }

        foreach (var anchor in Anchors)
        {
            clone.Anchors.Add(anchor.Clone());
        }

        clone.Animations = Animations.ConvertAll(animation => animation.Clone());
        return clone;
    }

    /// <summary>The animation of a trigger, by its place among those; null when the body has none there.</summary>
    public BodyRigAnimation? Animation(BodyRigTrigger trigger, int number = 0)
    {
        foreach (var animation in Animations)
        {
            if (animation.Trigger == trigger && number-- == 0)
                return animation;
        }

        return null;
    }

    /// <summary>The frames shown for a trigger, or null when the body has none.</summary>
    public List<BodyRigFrame>? Frames(BodyRigTrigger trigger, int number = 0)
    {
        return Animation(trigger, number)?.Frames;
    }

    /// <summary>How many animations of a trigger the body has.</summary>
    public int Count(BodyRigTrigger trigger)
    {
        var count = 0;
        foreach (var animation in Animations)
        {
            if (animation.Trigger == trigger)
                count++;
        }

        return count;
    }

    /// <summary>The anchor for a slot, or for a part's held item or gear mount; null when the body has none.</summary>
    public BodyRigAnchor? GetAnchor(BodyRigAnchorSlot slot, int part = -1)
    {
        foreach (var anchor in Anchors)
        {
            if (anchor.Slot == slot && (!BodyRigRules.IsPartAnchor(slot) || anchor.Part == part))
                return anchor;
        }

        return null;
    }
}

/// <summary>One part of a <see cref="BodyRigData"/>.</summary>
[Serializable, NetSerializable]
public sealed class BodyRigPart
{
    public string Name = "";

    /// <summary>
    /// Straight-alpha RGBA of a sheet of the four facings, laid out as an RSI state (south and north on the top
    /// row, east and west below), row by row. Its alpha is the part's whole silhouette, also where another part
    /// hides it.
    /// </summary>
    public byte[] Pixels = Array.Empty<byte>();

    public BodyRigKind Kind;

    public BodyRigAbility Abilities;

    /// <summary>Which of the wearer's colours the art is multiplied by.</summary>
    public BodyRigTint Tint;

    public BodyRigSide Side;

    /// <summary>The gear mount the part has (<see cref="GearMounts.WGGearMountPrototype"/>), or nothing.</summary>
    public string Mount = "";

    /// <summary>The part this one is attached to, -1 for none. Losing a part hides everything attached to it.</summary>
    public int Parent = -1;

    /// <summary>
    /// The human part whose clothing the part wears, for each of <see cref="BodyRigRules.WarpedSlots"/>; a limb can
    /// wear a uniform's leg and no shoe.
    /// </summary>
    public BodyRigWear[] Wears = new BodyRigWear[BodyRigRules.WarpedSlots.Length];

    /// <summary>Where the part draws, per facing (south, north, east, west).</summary>
    public BodyRigDepth[] Depth = { BodyRigDepth.Body, BodyRigDepth.Body, BodyRigDepth.Body, BodyRigDepth.Body };

    /// <summary>Draw order within its depth, per facing; lower draws first, the earlier part first on a tie.</summary>
    public int[] Order = new int[BodyRigRules.Facings];

    /// <summary>Wears one human part's clothing in every slot.</summary>
    public void WearAll(BodyRigWear wear)
    {
        Array.Fill(Wears, wear);
    }

    /// <summary>The part with other art, sharing all else with it.</summary>
    public BodyRigPart With(byte[] pixels)
    {
        return new BodyRigPart
        {
            Name = Name,
            Pixels = pixels,
            Kind = Kind,
            Abilities = Abilities,
            Tint = Tint,
            Mount = Mount,
            Side = Side,
            Parent = Parent,
            Wears = Wears,
            Depth = Depth,
            Order = Order,
        };
    }

    public BodyRigPart Clone()
    {
        return new BodyRigPart
        {
            Name = Name,
            Pixels = (byte[]) Pixels.Clone(),
            Kind = Kind,
            Abilities = Abilities,
            Tint = Tint,
            Mount = Mount,
            Side = Side,
            Parent = Parent,
            Wears = (BodyRigWear[]) Wears.Clone(),
            Depth = (BodyRigDepth[]) Depth.Clone(),
            Order = (int[]) Order.Clone(),
        };
    }
}

/// <summary>An offset per facing, in pixels, from where a human wears a slot; or the slot hidden.</summary>
[Serializable, NetSerializable]
public sealed class BodyRigAnchor
{
    public BodyRigAnchorSlot Slot;

    /// <summary>The part a held item's or gear mount's anchor is for; -1 otherwise.</summary>
    public int Part = -1;

    public bool Hidden;

    /// <summary>Right, per facing.</summary>
    public int[] X = new int[BodyRigRules.Facings];

    /// <summary>Down, per facing.</summary>
    public int[] Y = new int[BodyRigRules.Facings];

    public BodyRigAnchor Clone()
    {
        return new BodyRigAnchor
        {
            Slot = Slot,
            Part = Part,
            Hidden = Hidden,
            X = (int[]) X.Clone(),
            Y = (int[]) Y.Clone(),
        };
    }
}

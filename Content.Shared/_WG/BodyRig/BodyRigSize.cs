using System.Linq;
using Content.Shared._WG.CharacterSize;
using Content.Shared.Body.Part;
using Content.Shared.Inventory;

namespace Content.Shared._WG.BodyRig;

/// <summary>What the size and make-up of a body's art come to in play, against a human's.</summary>
public static class BodyRigSize
{
    /// <summary>Counts what the parts of a body show, each by itself and all together.</summary>
    public static void Measure(BodyRigData rig)
    {
        rig.Measurements = Dimensions(rig);
        foreach (var part in rig.Parts)
        {
            part.Area = BodyRigRules.SolidPixels(part);
        }
    }

    /// <summary>Cache only immutable editor snapshots. Cloning a draft discards its measurements.</summary>
    public static CharacterSizeMetrics Preview(BodyRigData? rig, (float Width, float Height) scale)
    {
        if (rig == null)
            return BodyMeasurements.Standard.Scale(scale);

        rig.Measurements ??= Dimensions(rig);
        return rig.Measurements.Value.Scale(scale);
    }

    /// <summary>Measure the largest spans and pixel counts across standing and persistent moving frames.</summary>
    public static BodyMeasurements Dimensions(BodyRigData rig)
    {
        if (rig.Measurements is { } known)
            return known;

        var most = Shown(rig);
        foreach (var animation in rig.Animations)
        {
            if (animation.Trigger == BodyRigTrigger.Pose && !animation.Stays)
                continue;

            foreach (var frame in animation.Frames)
            {
                var next = Shown(BodyRigPose.Apply(rig, frame));
                most = new BodyMeasurements(Math.Max(most.Pixels, next.Pixels), Math.Max(most.Solid, next.Solid),
                    Math.Max(most.Width, next.Width), Math.Max(most.Height, next.Height));
            }
        }

        return most;
    }

    private static BodyMeasurements Shown(BodyRigData rig)
    {
        var shown = new byte[BodyRigRules.SheetBytes(rig.Canvas) / 4];
        var core = BodyRigRules.Core(rig);
        for (var index = 0; index < rig.Parts.Count; index++)
        {
            var part = rig.Parts[index];
            var physical = part.Kind != BodyRigKind.None || (core & (1UL << index)) != 0;
            for (var i = 3; i < part.Pixels.Length; i += 4)
            {
                if (part.Pixels[i] >= BodyRigRules.SolidAlpha)
                    shown[i / 4] |= physical ? (byte) 2 : (byte) 1;
            }
        }

        var side = rig.Canvas;
        var visible = 0;
        var solid = 0;
        var width = 0;
        var height = 0;
        for (var facing = 0; facing < 4; facing++)
        {
            var left = side;
            var top = side;
            var right = -1;
            var bottom = -1;
            for (var i = 0; i < side * side; i++)
            {
                var pixel = shown[BodyRigRules.PixelIndex(side, facing, i % side, i / side) / 4];
                if (pixel == 0)
                    continue;

                visible++;
                if (pixel == 1)
                    continue;

                solid++;
                left = Math.Min(left, i % side);
                right = Math.Max(right, i % side);
                top = Math.Min(top, i / side);
                bottom = Math.Max(bottom, i / side);
            }

            width = Math.Max(width, right - left + 1);
            height = Math.Max(height, bottom - top + 1);
        }

        return new BodyMeasurements(visible, solid, width, height);
    }

    /// <summary>How many pixels a part shows over all facings.</summary>
    public static int Area(BodyRigPart part)
    {
        return part.Area ?? BodyRigRules.SolidPixels(part);
    }

    /// <summary>
    /// How tough a limb is for its kind, by its size in steps: what it takes before it is cut off, to a human's. A part
    /// that isn't a limb has no size.
    /// </summary>
    public static float Toughness(BodyRigPart part)
    {
        // What the human's limb of its kind shows. There is no human tail or segment: an arm with its hand, a torso's half.
        var human = part.Kind switch
        {
            BodyRigKind.Arm => 64f,
            BodyRigKind.Hand => 45f,
            BodyRigKind.Leg => 99f,
            BodyRigKind.Foot => 68f,
            BodyRigKind.Tail => 110f,
            BodyRigKind.Segment => 240f,
            _ => 0f,
        };

        var area = Area(part);
        if (human <= 0f || area <= 0)
            return 1f;

        return (area / human) switch
        {
            < 0.4f => 0.6f,
            < 0.7f => 0.8f,
            < 1.6f => 1f,
            < 3f => 1.25f,
            _ => 1.5f,
        };
    }

    /// <summary>The slots a body was made with nothing to wear them on, beyond gloves and shoes, which go by its limbs.</summary>
    public static SlotFlags ClosedSlots(BodyRigData rig)
    {
        var closed = SlotFlags.NONE;

        // It still breathes, sees and hears, with the head that isn't drawn: masks, glasses and headsets go on.
        if (BodyRigRules.Count(rig, BodyRigKind.Head) == 0)
            closed |= SlotFlags.HEAD | SlotFlags.BALACLAVA | SlotFlags.HELMETCOVER | SlotFlags.HELMETATTACHMENT;

        if (BodyRigRules.Limbs(rig, BodyPartType.Arm, BodyPartSymmetry.Left).Count == 0)
            closed |= SlotFlags.ARMBANDLEFT;

        if (BodyRigRules.Limbs(rig, BodyPartType.Arm, BodyPartSymmetry.Right).Count == 0)
            closed |= SlotFlags.ARMBANDRIGHT;

        return closed;
    }

    /// <summary>
    /// The human parts armour in a warped slot must be made for to protect a part. Null where that goes by its type, as
    /// for any limb that isn't a tail or a segment; empty where it is bare and nothing protects it.
    /// </summary>
    public static BodyPartType[]? Protects(BodyRigPart part, int slot)
    {
        var wear = part.Wears[slot];
        if (part.Kind is BodyRigKind.Tail or BodyRigKind.Segment)
            return Protects(wear);

        var bare = wear == BodyRigWear.None
                   || wear != BodyRigWear.Under
                   && !BodyRigRules.Covers(slot, wear)
                   && BodyRigRules.Covers(slot, BodyRigRules.DefaultWear(part.Kind, part.Side));
        return bare ? Array.Empty<BodyPartType>() : null;
    }

    /// <summary>
    /// The human parts armour must be made for to protect a tail or segment that wears its slot like this: what it is
    /// drawn in, so a vest leaves what is wrapped in trousers bare. Empty if nothing protects it.
    /// </summary>
    public static BodyPartType[] Protects(BodyRigWear wear)
    {
        return wear switch
        {
            BodyRigWear.None => Array.Empty<BodyPartType>(),
            BodyRigWear.Wrap => new[] { BodyPartType.Torso, BodyPartType.Leg },
            BodyRigWear.Head => new[] { BodyPartType.Head },
            BodyRigWear.LArm or BodyRigWear.RArm => new[] { BodyPartType.Arm },
            BodyRigWear.LHand or BodyRigWear.RHand => new[] { BodyPartType.Hand },
            BodyRigWear.LLeg or BodyRigWear.RLeg => new[] { BodyPartType.Leg },
            BodyRigWear.LFoot or BodyRigWear.RFoot => new[] { BodyPartType.Foot },
            _ => new[] { BodyPartType.Torso },
        };
    }
}

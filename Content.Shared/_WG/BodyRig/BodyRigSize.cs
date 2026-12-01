using Content.Shared.Body.Part;
using Content.Shared.Inventory;

namespace Content.Shared._WG.BodyRig;

/// <summary>What the size and make-up of a body's art come to in play, against a human's.</summary>
public static class BodyRigSize
{
    /// <summary>The pixels a human shows, over all facings.</summary>
    private const float HumanArea = 1046f;

    /// <summary>The radius of the circle a human is hit in.</summary>
    private const float HumanRadius = 0.35f;

    private const float RadiusStep = 0.05f;
    private const float MinRadius = 0.25f;
    private const float MaxRadius = 0.65f;

    private const float MassStep = 0.25f;
    private const float MinMass = 0.5f;
    private const float MaxMass = 2f;

    /// <summary>Counts what the parts of a body show, each by itself and all together.</summary>
    public static void Measure(BodyRigData rig)
    {
        rig.Area = Silhouette(rig);
        foreach (var part in rig.Parts)
        {
            part.Area = BodyRigRules.OpaquePixels(part);
        }
    }

    /// <summary>How many pixels a body shows over all facings, where its parts overlap only once.</summary>
    public static int Silhouette(BodyRigData rig)
    {
        if (rig.Area is { } known)
            return known;

        var shown = new bool[BodyRigRules.SheetBytes(rig.Canvas) / 4];
        foreach (var part in rig.Parts)
        {
            for (var i = 3; i < part.Pixels.Length && i / 4 < shown.Length; i += 4)
            {
                shown[i / 4] |= part.Pixels[i] > 0;
            }
        }

        var count = 0;
        foreach (var pixel in shown)
        {
            if (pixel)
                count++;
        }

        return count;
    }

    /// <summary>How many pixels a part shows over all facings.</summary>
    public static int Area(BodyRigPart part)
    {
        return part.Area ?? BodyRigRules.OpaquePixels(part);
    }

    /// <summary>The radius of the circle a body is hit in, in steps.</summary>
    public static float Radius(int silhouette)
    {
        var radius = HumanRadius * MathF.Sqrt(silhouette / HumanArea);
        return Math.Clamp(MathF.Round(radius / RadiusStep) * RadiusStep, MinRadius, MaxRadius);
    }

    /// <summary>A body's mass to that of its species, in steps.</summary>
    public static float Mass(int silhouette)
    {
        return Math.Clamp(MathF.Round(silhouette / HumanArea / MassStep) * MassStep, MinMass, MaxMass);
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

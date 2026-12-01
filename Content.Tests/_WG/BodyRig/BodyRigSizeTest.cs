using System;
using Content.Shared._WG.BodyRig;
using Content.Shared.Body.Part;
using Content.Shared.Inventory;
using NUnit.Framework;

namespace Content.Tests._WG.BodyRig;

/// <summary>What the size and make-up of a body come to in play.</summary>
[TestFixture]
[TestOf(typeof(BodyRigSize))]
public sealed class BodyRigSizeTest
{
    private static BodyRigPart Part(BodyRigKind kind, int pixels, int from = 0)
    {
        var part = new BodyRigPart { Kind = kind, Pixels = new byte[BodyRigRules.SheetBytes(BodyRigRules.FrameSize)] };
        for (var i = from; i < from + pixels; i++)
        {
            part.Pixels[i * 4 + 3] = 255;
        }

        return part;
    }

    /// <summary>A human's size changes nothing, and what it does change comes in steps between two limits.</summary>
    [TestCase(1046, 0.35f, 1f)]
    [TestCase(1200, 0.35f, 1.25f)]
    [TestCase(240, 0.25f, 0.5f)]
    [TestCase(2200, 0.5f, 2f)]
    [TestCase(16384, 0.65f, 2f)]
    public void SizeComesInSteps(int pixels, float radius, float mass)
    {
        Assert.That(BodyRigSize.Radius(pixels), Is.EqualTo(radius).Within(0.001f));
        Assert.That(BodyRigSize.Mass(pixels), Is.EqualTo(mass).Within(0.001f));
    }

    /// <summary>Parts drawn over one another don't make a body larger, and it keeps its size without its art.</summary>
    [Test]
    public void OverlapCountsOnce()
    {
        var rig = new BodyRigData();
        rig.Parts.Add(Part(BodyRigKind.Torso, 300));
        rig.Parts.Add(Part(BodyRigKind.Arm, 300));
        rig.Parts.Add(Part(BodyRigKind.Leg, 100, 250));
        Assert.That(BodyRigSize.Silhouette(rig), Is.EqualTo(350));

        BodyRigSize.Measure(rig);
        foreach (var part in rig.Parts)
        {
            part.Pixels = Array.Empty<byte>();
        }

        Assert.That(BodyRigSize.Silhouette(rig), Is.EqualTo(350));
        Assert.That(BodyRigSize.Area(rig.Parts[2]), Is.EqualTo(100));
    }

    [TestCase(BodyRigKind.Arm, 64, 1f)]
    [TestCase(BodyRigKind.Arm, 20, 0.6f)]
    [TestCase(BodyRigKind.Arm, 400, 1.5f)]
    [TestCase(BodyRigKind.Leg, 200, 1.25f)]
    [TestCase(BodyRigKind.Torso, 4000, 1f)]
    [TestCase(BodyRigKind.Head, 10, 1f)]
    public void LimbsAreAsToughAsTheyAreLarge(BodyRigKind kind, int pixels, float toughness)
    {
        Assert.That(BodyRigSize.Toughness(Part(kind, pixels)), Is.EqualTo(toughness));
    }

    /// <summary>Without a head nothing goes on it; but a mask, glasses and a headset do, as it breathes, sees and hears.</summary>
    [Test]
    public void SlotsAreClosed()
    {
        var rig = new BodyRigData();
        rig.Parts.Add(Part(BodyRigKind.Torso, 300));
        var closed = BodyRigSize.ClosedSlots(rig);
        Assert.That(closed.HasFlag(SlotFlags.HEAD | SlotFlags.BALACLAVA | SlotFlags.ARMBANDLEFT), Is.True);
        Assert.That(closed & (SlotFlags.MASK | SlotFlags.EYES | SlotFlags.EARS), Is.EqualTo(SlotFlags.NONE));

        rig.Parts.Add(Part(BodyRigKind.Head, 100));
        rig.Parts.Add(Part(BodyRigKind.Arm, 100));
        rig.Parts[^1].Side = BodyRigSide.Left;
        Assert.That(BodyRigSize.ClosedSlots(rig), Is.EqualTo(SlotFlags.ARMBANDRIGHT));
    }

    /// <summary>A part is protected by what it is drawn in.</summary>
    [Test]
    public void ArmorProtectsWhatWearsIt()
    {
        Assert.That(BodyRigSize.Protects(BodyRigWear.None), Is.Empty);
        Assert.That(BodyRigSize.Protects(BodyRigWear.Under), Is.EqualTo(new[] { BodyPartType.Torso }));
        Assert.That(BodyRigSize.Protects(BodyRigWear.LLeg), Is.EqualTo(new[] { BodyPartType.Leg }));
        Assert.That(BodyRigSize.Protects(BodyRigWear.Wrap), Is.EqualTo(new[] { BodyPartType.Torso, BodyPartType.Leg }));
    }
}

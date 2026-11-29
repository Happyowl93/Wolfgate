using System;
using Content.Client._WG.CharacterStudio;
using Content.Shared._WG.BodyRig;
using NUnit.Framework;
using Robust.Shared.Maths;
using Color = Robust.Shared.Maths.Color;

namespace Content.Tests._WG.BodyRig;

/// <summary>The frames of a body's animations: how they are stored, checked and put on the body, and kept right by edits.</summary>
[TestFixture]
[TestOf(typeof(BodyRigPose))]
public sealed class BodyRigAnimationTest
{
    private const int Torso = 0;
    private const int Leg = 1;
    private const int Foot = 2;

    /// <summary>A torso, a leg on it and a foot on that.</summary>
    private static BodyRigData Body()
    {
        var rig = new BodyRigData();
        rig.Parts.Add(Block(BodyRigKind.Torso, -1, 10, 6, 12, 10));
        rig.Parts.Add(Block(BodyRigKind.Leg, Torso, 12, 16, 4, 8));
        rig.Parts.Add(Block(BodyRigKind.Foot, Leg, 12, 24, 5, 3));
        return rig;
    }

    private static BodyRigPart Block(BodyRigKind kind, int parent, int left, int top, int width, int height)
    {
        return new BodyRigPart { Kind = kind, Side = kind == BodyRigKind.Torso ? BodyRigSide.Middle : BodyRigSide.Right, Parent = parent, Pixels = Sheet(left, top, width, height) };
    }

    private static byte[] Sheet(int left, int top, int width, int height)
    {
        var sheet = new byte[BodyRigRules.SheetBytes(BodyRigRules.FrameSize)];
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            for (var y = top; y < top + height; y++)
            {
                for (var x = left; x < left + width; x++)
                {
                    sheet.AsSpan(BodyRigRules.PixelIndex(BodyRigRules.FrameSize, f, x, y), 4).Fill(255);
                }
            }
        }

        return sheet;
    }

    /// <summary>Two frames: the leg up and aside with the foot drawn anew, and the torso down.</summary>
    private static BodyRigData Walker()
    {
        var rig = Body();
        var frames = new BodyRigAnimation();
        frames.Frames.Add(new BodyRigFrame { Time = 90 });
        frames.Frames.Add(new BodyRigFrame { Time = 150 });
        frames.Frames[0].Parts.Add(new BodyRigFramePart { Part = Leg, X = new[] { 1, -1, 2, -2 }, Y = new[] { -2, -2, -2, -2 } });
        frames.Frames[0].Parts.Add(new BodyRigFramePart { Part = Foot, Pixels = Sheet(13, 22, 5, 2) });
        frames.Frames[1].Parts.Add(new BodyRigFramePart { Part = Torso, Y = new[] { 1, 1, 1, 1 } });
        rig.Animations.Add(frames);
        return rig;
    }

    private static BodyRigFrame Frame(BodyRigData rig, int index)
    {
        return rig.Frames(BodyRigTrigger.Walk)![index];
    }

    private static string? Check(BodyRigData rig, int maxFrames = BodyRigRules.MaxFramesCap)
    {
        return BodyRigRules.Validate(rig, BodyRigRules.Limits.Default with { MaxFrames = maxFrames });
    }

    [Test]
    public void StillBodiesKeepTheirBytes()
    {
        var still = BodyRigCodec.Encode(Body(), false);
        var walker = BodyRigCodec.Encode(Walker(), false);
        Assert.That(still[4], Is.EqualTo(4), "The hash of every body saved before depends on it.");
        Assert.That(walker[4], Is.EqualTo(5));
        walker[4] = still[4];
        Assert.That(walker.AsSpan(0, still.Length).ToArray(), Is.EqualTo(still), "Animations only come after all else.");
    }

    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public void StoresAnimations(bool png)
    {
        var rig = Walker();
        Assert.That(Check(rig), Is.Null);
        var read = BodyRigCodec.Decode(BodyRigCodec.Encode(rig, png), BodyRigTestPixels.Read);
        Assert.That(read, Is.Not.Null);
        Assert.That(BodyRigCodec.Encode(read!, false), Is.EqualTo(BodyRigCodec.Encode(rig, false)));
        Assert.Multiple(() =>
        {
            Assert.That(Frame(read!, 0).Time, Is.EqualTo(90));
            Assert.That(Frame(read!, 0).Get(Leg)!.X, Is.EqualTo(new[] { 1, -1, 2, -2 }));
            Assert.That(Frame(read!, 0).Get(Leg)!.Pixels, Is.Null);
            Assert.That(Frame(read!, 0).Get(Foot)!.Pixels, Is.EqualTo(Sheet(13, 22, 5, 2)));
        });

        // Cut short anywhere, it is refused and not thrown over.
        var bytes = BodyRigCodec.Encode(rig, png);
        for (var length = BodyRigCodec.Encode(Body(), png).Length; length < bytes.Length; length += 7)
        {
            Assert.That(BodyRigCodec.Decode(bytes.AsSpan(0, length).ToArray(), BodyRigTestPixels.Read), Is.Null);
        }
    }

    [Test]
    public void RejectsBadAnimations()
    {
        Refuses("wg-body-rig-error-invalid", rig => Frame(rig, 0).Parts[0].Part = 3);
        Refuses("wg-body-rig-error-invalid", rig => Frame(rig, 0).Parts[0].X = new int[3]);
        Refuses("wg-body-rig-error-invalid", rig => Frame(rig, 0).Parts[0].Y[2] = int.MinValue);
        Refuses("wg-body-rig-error-invalid", rig => Frame(rig, 0).Parts[1].Pixels = new byte[4]);
        Refuses("wg-body-rig-error-invalid", rig => Frame(rig, 0).Parts[1].Part = Leg);
        Refuses("wg-body-rig-error-invalid", rig => Frame(rig, 0).Parts[0] = null!);
        Refuses("wg-body-rig-error-invalid", rig => Frame(rig, 0).Time = BodyRigRules.MinFrameTime - 1);
        Refuses("wg-body-rig-error-invalid", rig => Frame(rig, 0).Time = BodyRigRules.MaxFrameTime + 1);
        Refuses("wg-body-rig-error-invalid", rig => rig.Animations.Add(rig.Animations[0].Clone()));
        Refuses("wg-body-rig-error-invalid", rig => rig.Animations[0].Trigger = (BodyRigTrigger) 200);
        Refuses("wg-body-rig-error-invalid", rig => rig.Animations[0] = null!);
        Refuses("wg-body-rig-error-invalid", rig => rig.Animations = null!);
        Refuses("wg-body-rig-error-frames", rig =>
        {
            while (rig.Animations[0].Frames.Count <= BodyRigRules.MaxFramesCap)
            {
                rig.Animations[0].Frames.Add(new BodyRigFrame());
            }
        });
        Refuses("wg-body-rig-error-redrawn", rig =>
        {
            for (var part = 3; part < 8; part++)
            {
                rig.Parts.Add(Block(BodyRigKind.None, Torso, 12, 10, 2, 2));
            }

            for (var n = 0; n < 5; n++)
            {
                var frame = new BodyRigFrame();
                for (var part = 1; part < 8; part++)
                {
                    frame.Parts.Add(new BodyRigFramePart { Part = part, Pixels = Sheet(10, 10, 4, 4) });
                }

                rig.Animations[0].Frames.Add(frame);
            }
        });

        // A frame in which the body can hardly be seen is as bad as such a body.
        Refuses("wg-body-rig-error-small-frame", rig => Frame(rig, 1).Parts[0].X[0] = BodyRigRules.FrameSize);
        Assert.That(Check(Walker(), 1), Is.EqualTo("wg-body-rig-error-frames"));
        Assert.That(Check(Walker(), 0), Is.EqualTo("wg-body-rig-error-frames-off"));
        Assert.That(Check(Body(), 0), Is.Null);

        // What changes nothing is dropped, and the rest put in order, so that equal bodies store equal bytes.
        var untidy = Walker();
        Frame(untidy, 0).Parts.Reverse();
        Frame(untidy, 1).Parts.Add(new BodyRigFramePart { Part = Leg });
        Assert.That(Check(untidy), Is.Null);
        Assert.That(BodyRigCodec.Encode(untidy, false), Is.EqualTo(BodyRigCodec.Encode(Walker(), false)));
        var empty = Body();
        empty.Animations.Add(new BodyRigAnimation());
        Assert.That(Check(empty), Is.Null);
        Assert.That(BodyRigCodec.Encode(empty, false), Is.EqualTo(BodyRigCodec.Encode(Body(), false)));
    }

    private static void Refuses(string error, Action<BodyRigData> spoil)
    {
        var rig = Walker();
        spoil(rig);
        Assert.That(Check(rig), Is.EqualTo(error));
    }

    [Test]
    public void FramesMovePartsWithTheirParents()
    {
        var rig = Walker();
        var before = BodyRigCodec.Encode(rig, false);
        var moves = BodyRigPose.Moves(rig, Frame(rig, 0));
        var posed = BodyRigPose.Apply(rig, Frame(rig, 0));
        Assert.Multiple(() =>
        {
            Assert.That(moves[Torso][0], Is.EqualTo(Vector2i.Zero));
            Assert.That(moves[Leg][2], Is.EqualTo(new Vector2i(2, -2)));
            Assert.That(moves[Foot][2], Is.EqualTo(new Vector2i(2, -2)), "The foot goes with the leg.");
            Assert.That(posed.Parts[Torso].Pixels, Is.SameAs(rig.Parts[Torso].Pixels));
            Assert.That(posed.Parts[Leg].Pixels, Is.Not.EqualTo(rig.Parts[Leg].Pixels));
            Assert.That(BodyRigRules.Opaque(posed.Parts[Leg], 32, 2, 14, 14), Is.True);
            Assert.That(BodyRigRules.Opaque(posed.Parts[Leg], 32, 2, 12, 14), Is.False);
            Assert.That(posed.Parts[Foot].Pixels, Is.EqualTo(Sheet(13, 22, 5, 2)), "What is drawn anew isn't moved further.");
            Assert.That(posed.Animations, Is.Empty);
        });

        foreach (var move in BodyRigPose.Moves(rig, Frame(rig, 1)))
        {
            Assert.That(move, Is.All.EqualTo(new Vector2i(0, 1)));
        }

        Assert.That(BodyRigCodec.Encode(rig, false), Is.EqualTo(before), "Posing changes nothing of the body.");
        var tinted = Walker();
        tinted.Parts[Foot].Tint = BodyRigTint.Skin;
        var red = BodyRigRules.Tint(tinted, Color.Red, Color.White);
        var at = BodyRigRules.PixelIndex(32, 0, 14, 22);
        Assert.That(Frame(red, 0).Get(Foot)!.Pixels![at + 1], Is.Zero);
        Assert.That(Frame(tinted, 0).Get(Foot)!.Pixels![at + 1], Is.EqualTo(255));
    }

    [Test]
    public void WhatLeavesTheCanvasIsLost()
    {
        var sheet = Sheet(0, 0, 32, 32);
        var by = new[] { new Vector2i(3, -4), new Vector2i(-40, 0), new Vector2i(0, 33), Vector2i.Zero };
        var shifted = BodyRigPose.Shift(sheet, 32, by);
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            for (var y = 0; y < 32; y++)
            {
                for (var x = 0; x < 32; x++)
                {
                    var from = new Vector2i(x, y) - by[f];
                    var expected = from.X is >= 0 and < 32 && from.Y is >= 0 and < 32 ? 255 : 0;
                    Assert.That(shifted[BodyRigRules.PixelIndex(32, f, x, y) + 3], Is.EqualTo(expected), $"{f} {x} {y}");
                }
            }
        }
    }

    [Test]
    public void AnchorsHaveCarriers()
    {
        var rig = Body();
        Assert.That(BodyRigPose.Carrier(rig, BodyRigAnchorSlot.Head, -1), Is.EqualTo(Torso), "Without a head.");
        rig.Parts.Add(Block(BodyRigKind.Head, Torso, 12, 0, 8, 6));
        Assert.Multiple(() =>
        {
            Assert.That(BodyRigPose.Carrier(rig, BodyRigAnchorSlot.Mask, -1), Is.EqualTo(3));
            Assert.That(BodyRigPose.Carrier(rig, BodyRigAnchorSlot.Back, -1), Is.EqualTo(Torso));
            Assert.That(BodyRigPose.Carrier(rig, BodyRigAnchorSlot.Hand, Foot), Is.EqualTo(Foot));
        });
    }

    [Test]
    public void PartsAreMovedInAFrame()
    {
        var rig = Walker();
        var up = new[] { new Vector2i(0, -1), new Vector2i(0, -1), new Vector2i(0, -1), new Vector2i(0, -1) };

        // With what is attached: only the leg's own move changes, and the foot drawn anew goes along.
        StudioBody.Pose(rig, Frame(rig, 0), Leg, up, true);
        Assert.That(Frame(rig, 0).Get(Leg)!.Y, Is.All.EqualTo(-3));
        Assert.That(Frame(rig, 0).Get(Foot)!.Y, Is.All.Zero);
        Assert.That(Frame(rig, 0).Get(Foot)!.Pixels, Is.EqualTo(Sheet(13, 21, 5, 2)));

        // Without: the foot is told to stay where it was.
        StudioBody.Pose(rig, Frame(rig, 1), Leg, up, false);
        var moves = BodyRigPose.Moves(rig, Frame(rig, 1));
        Assert.That(moves[Leg][0], Is.EqualTo(Vector2i.Zero));
        Assert.That(moves[Foot][0], Is.EqualTo(new Vector2i(0, 1)));

        StudioBody.ResetPart(rig, Frame(rig, 0), Foot);
        Assert.That(Frame(rig, 0).Get(Foot), Is.Null);
        StudioBody.ResetPart(rig, Frame(rig, 0), Leg);
        Assert.That(Frame(rig, 0).Parts, Is.Empty);
    }

    [Test]
    public void EditsKeepTheFramesRight()
    {
        // Taken out, the leg leaves its move to the foot.
        var rig = Walker();
        StudioBody.Remove(rig, Leg);
        Assert.That(rig.Parts[1].Kind, Is.EqualTo(BodyRigKind.Foot));
        Assert.That(BodyRigPose.Moves(rig, Frame(rig, 0))[1][2], Is.EqualTo(new Vector2i(2, -2)));
        Assert.That(Frame(rig, 0).Get(1)!.Pixels, Is.EqualTo(Sheet(13, 22, 5, 2)));
        Assert.That(Check(rig), Is.Null);

        rig = Walker();
        var at = StudioBody.Reorder(rig, Leg, 3);
        Assert.That(at, Is.EqualTo(2));
        Assert.That(BodyRigPose.Moves(rig, Frame(rig, 0))[at][2], Is.EqualTo(new Vector2i(2, -2)));
        Assert.That(Frame(rig, 0).Get(1)!.Pixels, Is.Not.Null);

        // A copy moves as what it copies does, and a twin as seen in a mirror.
        rig = Walker();
        var copy = StudioBody.Duplicate(rig, Leg, name => name);
        Assert.That(BodyRigPose.Moves(rig, Frame(rig, 0))[copy][2], Is.EqualTo(new Vector2i(2, -2)));
        var twin = StudioBody.Mirror(rig, Leg, name => name);
        Assert.Multiple(() =>
        {
            Assert.That(BodyRigPose.Moves(rig, Frame(rig, 0))[twin][0], Is.EqualTo(new Vector2i(-1, -2)));
            Assert.That(BodyRigPose.Moves(rig, Frame(rig, 0))[twin][2], Is.EqualTo(new Vector2i(2, -2)), "East shows what west did.");
            Assert.That(Frame(rig, 0).Get(twin + 1)!.Pixels, Is.Not.Null.And.Not.EqualTo(Sheet(13, 22, 5, 2)));
            Assert.That(Check(rig), Is.Null);
        });

        // Parts of a body with as many frames bring theirs along; of any other they don't.
        rig = Walker();
        var first = StudioBody.Graft(rig, StudioBody.Extract(Walker(), Leg), Torso);
        Assert.That(BodyRigPose.Moves(rig, Frame(rig, 0))[first + 1][2], Is.EqualTo(new Vector2i(2, -2)));
        rig = Walker();
        Frame(rig, 0).Parts.Clear();
        rig.Animations[0].Frames.RemoveAt(1);
        first = StudioBody.Graft(rig, StudioBody.Extract(Walker(), Leg), Torso);
        Assert.That(BodyRigPose.Moves(rig, Frame(rig, 0))[first][2], Is.EqualTo(Vector2i.Zero));
        Assert.That(Check(rig), Is.Null);

        rig = Walker();
        StudioBody.Resize(rig, BodyRigRules.MaxCanvas);
        Assert.That(Check(rig), Is.Null);
        StudioBody.Resize(rig, BodyRigRules.FrameSize);
        Assert.That(BodyRigCodec.Encode(rig, false), Is.EqualTo(BodyRigCodec.Encode(Walker(), false)));

        // What was drawn anew moves with the part, unlike what only lists a move.
        var down = new[] { new Vector2i(0, 2), new Vector2i(0, 2), new Vector2i(0, 2), new Vector2i(0, 2) };
        StudioBody.Move(rig, StudioBody.Subtree(rig, Leg), down);
        Assert.That(Frame(rig, 0).Get(Foot)!.Pixels, Is.EqualTo(Sheet(13, 24, 5, 2)));
    }

    [Test]
    public void FramesAreAddedAndRemoved()
    {
        var rig = Body();
        Assert.That(StudioBody.AddFrame(rig, BodyRigTrigger.Walk, -1), Is.Zero);
        StudioBody.Pose(rig, Frame(rig, 0), Leg, new[] { Vector2i.One, Vector2i.One, Vector2i.One, Vector2i.One }, true);
        Assert.That(StudioBody.AddFrame(rig, BodyRigTrigger.Walk, -1), Is.EqualTo(1));
        Assert.That(Frame(rig, 1).Parts, Is.Empty, "From the standing body.");
        Assert.That(StudioBody.AddFrame(rig, BodyRigTrigger.Walk, 0), Is.EqualTo(1));
        Assert.That(Frame(rig, 1).Get(Leg)!.X, Is.All.EqualTo(1));
        StudioBody.Pose(rig, Frame(rig, 1), Leg, new[] { Vector2i.One, Vector2i.One, Vector2i.One, Vector2i.One }, true);
        Assert.That(Frame(rig, 0).Get(Leg)!.X, Is.All.EqualTo(1), "A copy is changed by itself.");
        for (var i = 0; i < 3; i++)
        {
            StudioBody.RemoveFrame(rig, BodyRigTrigger.Walk, 0);
        }

        Assert.That(rig.Animations, Is.Empty);
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Content.Shared._WG.BodyRig;
using NUnit.Framework;

namespace Content.Tests._WG.BodyRig;

/// <summary>Clothing maps baked from the shipped human sprites.</summary>
[TestFixture]
[TestOf(typeof(BodyRigBaker))]
public sealed class BodyRigBakerTest
{
    private List<byte[]> _sheets = default!;
    private BodyRigHuman _human = default!;

    [OneTimeSetUp]
    public void LoadHuman()
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (dir != null && !Directory.Exists(Path.Combine(dir, "Resources")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);

        _sheets = new List<byte[]>();
        foreach (var state in BodyRigHuman.States)
        {
            var png = File.ReadAllBytes(Path.Combine(dir!, "Resources", "Textures", BodyRigHuman.Rsi, $"{state}.png"));
            var sheet = BodyRigCodec.FromPng(png, BodyRigRules.FrameSize, BodyRigTestPixels.Read);
            Assert.That(sheet, Is.Not.Null, state);
            _sheets.Add(sheet!);
        }

        _human = new BodyRigHuman(_sheets);
    }

    private static IEnumerable<(int Slot, int Facing, int X, int Y, int Sx, int Sy)> Drawn(BodyRigBaked baked)
    {
        for (var s = 0; s < baked.Maps.Length; s++)
        {
            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                for (var y = 0; y < baked.Canvas; y++)
                {
                    for (var x = 0; x < baked.Canvas; x++)
                    {
                        var o = BodyRigRules.PixelIndex(baked.Canvas, f, x, y);
                        if (baked.Maps[s][o + 3] == 0)
                            continue;

                        yield return (s, f, x, y,
                            x / baked.Scale + baked.Maps[s][o] - 128,
                            y / baked.Scale + baked.Maps[s][o + 1] - 128);
                    }
                }
            }
        }
    }

    /// <summary>The human template moved into a 64 canvas with its frame at the bottom middle.</summary>
    private BodyRigData LargeHuman()
    {
        var rig = BodyRigHuman.Template(_sheets);
        rig.Canvas = BodyRigRules.MaxCanvas;
        rig.FrameX = 16;
        rig.FrameY = 32;
        foreach (var part in rig.Parts)
        {
            var large = new byte[BodyRigRules.SheetBytes(rig.Canvas)];
            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                for (var y = 0; y < BodyRigRules.FrameSize; y++)
                {
                    for (var x = 0; x < BodyRigRules.FrameSize; x++)
                    {
                        System.Array.Copy(part.Pixels, BodyRigRules.PixelIndex(BodyRigRules.FrameSize, f, x, y),
                            large, BodyRigRules.PixelIndex(rig.Canvas, f, x + rig.FrameX, y + rig.FrameY), 4);
                    }
                }
            }

            part.Pixels = large;
        }

        return rig;
    }

    [Test]
    public void TemplateIsValid()
    {
        Assert.That(BodyRigRules.Validate(BodyRigHuman.Template(_sheets), BodyRigRules.Limits.Default), Is.Null);
        Assert.That(BodyRigRules.Validate(LargeHuman(), BodyRigRules.Limits.Default), Is.Null);
    }

    /// <summary>A human drawn through its own maps wears every garment exactly as drawn, at either canvas size.</summary>
    /// <summary>Every client bakes every body it sees, so the largest body must bake quickly.</summary>
    [Test]
    public void LargestBodyBakesQuickly()
    {
        var rig = LargeHuman();
        while (rig.Parts.Count < BodyRigRules.MaxPartsCap)
        {
            var extra = rig.Parts[2 + rig.Parts.Count % 8].Clone();
            extra.Kind = BodyRigKind.None;
            rig.Parts.Add(extra);
        }

        BodyRigBaker.Bake(rig, _human, BodyRigRules.AllPresent(rig));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        BodyRigBaker.Bake(rig, _human, BodyRigRules.AllPresent(rig));
        watch.Stop();

        TestContext.Out.WriteLine($"24 parts on a 64 canvas baked in {watch.ElapsedMilliseconds} ms");
        Assert.That(watch.ElapsedMilliseconds, Is.LessThan(1000));
    }

    [Test]
    public void HumanMapsAreIdentity([Values(false, true)] bool large)
    {
        var rig = large ? LargeHuman() : BodyRigHuman.Template(_sheets);
        var baked = BodyRigBaker.Bake(rig, _human, BodyRigRules.AllPresent(rig));
        Assert.That(baked.Scale, Is.EqualTo(large ? 2 : 1));

        var outer = System.Array.IndexOf(BodyRigRules.WarpedSlots, "outerClothing");
        var covered = new HashSet<(int, int, int)>();
        foreach (var (slot, facing, x, y, sx, sy) in Drawn(baked))
        {
            Assert.That((sx, sy), Is.EqualTo((x - rig.FrameX, y - rig.FrameY)),
                $"{BodyRigRules.WarpedSlots[slot]} facing {facing} at {x},{y}");

            if (slot == outer)
                covered.Add((facing, sx, sy));
        }

        // Outer clothing dresses every human part, so the whole frame is drawn.
        Assert.That(covered, Has.Count.EqualTo(BodyRigRules.Facings * BodyRigRules.FrameSize * BodyRigRules.FrameSize));
    }

    /// <summary>
    /// On a body with arms moved out and a second pair of arms, a part's own pixels only ever show cloth of the
    /// human part it wears: a sleeve never picks up chest cloth.
    /// </summary>
    [Test]
    public void PartsWearOnlyTheirOwnCloth()
    {
        var rig = BodyRigHuman.Template(_sheets);
        foreach (var index in new[] { 2, 3, 8, 9 })
        {
            var arm = rig.Parts[index];
            var side = arm.Side == BodyRigSide.Right ? -2 : 2;
            arm.Pixels = Shift(arm.Pixels, side, 0);

            var extra = arm.Clone();
            extra.Pixels = Shift(arm.Pixels, 0, 6);
            rig.Parts.Add(extra);
        }

        Assert.That(BodyRigRules.Validate(rig, BodyRigRules.Limits.Default with { MaxHolders = 4 }), Is.Null);

        var baked = BodyRigBaker.Bake(rig, _human, BodyRigRules.AllPresent(rig));
        var showing = BodyRigRules.Showing(rig, BodyRigRules.AllPresent(rig));
        var top = TopParts(rig, showing);
        var checkedPixels = 0;
        foreach (var (slot, facing, x, y, sx, sy) in Drawn(baked))
        {
            Assert.That(sx is >= 0 and < BodyRigRules.FrameSize && sy is >= 0 and < BodyRigRules.FrameSize,
                $"{BodyRigRules.WarpedSlots[slot]} facing {facing} at {x},{y} samples outside the frame");

            var part = top[facing][y * rig.Canvas + x];
            if (part < 0)
                continue;

            var cell = _human.Cell[facing][sy * BodyRigRules.FrameSize + sx];
            Assert.That((BodyRigWear) (cell + 1), Is.EqualTo(rig.Parts[part].Wears[slot]),
                $"{BodyRigRules.WarpedSlots[slot]} facing {facing} at {x},{y} on {rig.Parts[part].Name}");
            checkedPixels++;
        }

        Assert.That(checkedPixels, Is.GreaterThan(500));
    }

    /// <summary>A limb bare in one slot loses that slot's cloth only, and one that takes another's samples it.</summary>
    [Test]
    public void SlotsAreWornApart()
    {
        var rig = BodyRigHuman.Template(_sheets);
        var leg = rig.Parts.FindIndex(p => p.Kind == BodyRigKind.Leg && p.Side == BodyRigSide.Left);
        var before = BodyRigBaker.Bake(rig, _human, BodyRigRules.AllPresent(rig));
        rig.Parts[leg].Wears[0] = BodyRigWear.None;
        var bare = BodyRigBaker.Bake(rig, _human, BodyRigRules.AllPresent(rig));
        rig.Parts[leg].Wears[0] = BodyRigWear.RLeg;
        var swapped = BodyRigBaker.Bake(rig, _human, BodyRigRules.AllPresent(rig));

        Assert.That(Cloth(bare), Is.Zero);
        Assert.That(Cloth(before), Is.GreaterThan(0));
        Assert.That(Cloth(swapped), Is.GreaterThan(0));
        Assert.That(swapped.Maps[0], Is.Not.EqualTo(before.Maps[0]));
        for (var s = 1; s < before.Maps.Length; s++)
        {
            Assert.That(bare.Maps[s], Is.EqualTo(before.Maps[s]), BodyRigRules.WarpedSlots[s]);
            Assert.That(swapped.Maps[s], Is.EqualTo(before.Maps[s]), BodyRigRules.WarpedSlots[s]);
        }

        // The leg's pixels the uniform dresses, from the front, where its boot isn't over it.
        int Cloth(BodyRigBaked baked)
        {
            var top = TopParts(rig, BodyRigRules.Showing(rig, BodyRigRules.AllPresent(rig)));
            return Drawn(baked).Count(p => p.Item1 == 0 && p.Item2 == 0 && top[0][p.Item4 * rig.Canvas + p.Item3] == leg);
        }
    }

    /// <summary>The part drawn on top at each canvas pixel among those at body depth, per facing.</summary>
    private static int[][] TopParts(BodyRigData rig, bool[] showing)
    {
        var top = new int[BodyRigRules.Facings][];
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            top[f] = new int[rig.Canvas * rig.Canvas];
            System.Array.Fill(top[f], -1);
            var order = new List<int>();
            for (var i = 0; i < rig.Parts.Count; i++)
            {
                if (showing[i] && rig.Parts[i].Depth[f] == BodyRigDepth.Body)
                    order.Add(i);
            }

            var facing = f;
            order.Sort((a, b) => rig.Parts[a].Order[facing] != rig.Parts[b].Order[facing]
                ? rig.Parts[a].Order[facing].CompareTo(rig.Parts[b].Order[facing])
                : a.CompareTo(b));

            foreach (var i in order)
            {
                for (var y = 0; y < rig.Canvas; y++)
                {
                    for (var x = 0; x < rig.Canvas; x++)
                    {
                        if (BodyRigRules.Opaque(rig.Parts[i], rig.Canvas, f, x, y))
                            top[f][y * rig.Canvas + x] = i;
                    }
                }
            }
        }

        return top;
    }

    private static byte[] Shift(byte[] pixels, int dx, int dy)
    {
        const int size = BodyRigRules.FrameSize;
        var shifted = new byte[pixels.Length];
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var tx = x + dx;
                    var ty = y + dy;
                    if (tx is < 0 or >= size || ty is < 0 or >= size)
                        continue;

                    System.Array.Copy(pixels, BodyRigRules.PixelIndex(size, f, x, y), shifted, BodyRigRules.PixelIndex(size, f, tx, ty), 4);
                }
            }
        }

        return shifted;
    }
}

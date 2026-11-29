using System.Numerics;
using Content.Shared._WG.BodyRig;

namespace Content.Client._WG.CharacterStudio;

/// <summary>What a garment does on a part of a body.</summary>
public enum StudioDressing : byte
{
    Worn,

    /// <summary>Worn, but not in the facings where the part draws behind the body or over clothing.</summary>
    Partly,

    /// <summary>An earlier part wears the same cloth, so this one only wears what lies next to it.</summary>
    Near,

    /// <summary>The garment has nothing on the human part this wears.</summary>
    Uncovered,

    /// <summary>It wears nothing, and clothing is cut away where it lies.</summary>
    Bare,

    /// <summary>It never draws with the body, so clothing can't reach it.</summary>
    Unreachable,
}

/// <summary>What the studio does to a body. Parts are told apart by index, so whatever moves them renumbers parents and anchors.</summary>
public static class StudioBody
{
    private const int MaxOrder = 255;

    /// <summary>Adds an empty part attached to another, drawn over what is there, and returns its index.</summary>
    public static int Add(BodyRigData body, int parent, string name)
    {
        var part = new BodyRigPart
        {
            Name = name,
            Pixels = new byte[BodyRigRules.SheetBytes(body.Canvas)],
            Parent = body.Parts.Count == 0 ? -1 : Math.Clamp(parent, 0, body.Parts.Count - 1),
            Kind = body.Parts.Count == 0 ? BodyRigKind.Torso : BodyRigKind.None,
        };

        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            part.Order[f] = Math.Min(MaxOrder, body.Parts.Count == 0 ? 0 : MaxOf(body, f) + 1);
        }

        part.WearAll(BodyRigRules.DefaultWear(part.Kind, part.Side));

        body.Parts.Add(part);
        return body.Parts.Count - 1;
    }

    private static int MaxOf(BodyRigData body, int facing)
    {
        var max = 0;
        foreach (var part in body.Parts)
        {
            max = Math.Max(max, part.Order[facing]);
        }

        return max;
    }

    public static int Duplicate(BodyRigData body, int index, string name)
    {
        var copy = body.Parts[index].Clone();
        copy.Name = name;
        body.Parts.Add(copy);
        CentreMount(body, body.Parts.Count - 1);
        return body.Parts.Count - 1;
    }

    /// <summary>Adds a part's twin on the other side: art flipped, east and west swapped, left and right swapped.</summary>
    public static int Mirror(BodyRigData body, int index, string name)
    {
        var part = body.Parts[index];
        var mirror = part.Clone();
        mirror.Name = name;
        mirror.Side = part.Side switch
        {
            BodyRigSide.Left => BodyRigSide.Right,
            BodyRigSide.Right => BodyRigSide.Left,
            _ => part.Side,
        };
        for (var s = 0; s < mirror.Wears.Length; s++)
        {
            mirror.Wears[s] = MirrorWear(part.Wears[s]);
        }

        mirror.Pixels = MirrorPixels(part.Pixels, body.Canvas);
        (mirror.Depth[2], mirror.Depth[3]) = (part.Depth[3], part.Depth[2]);
        (mirror.Order[2], mirror.Order[3]) = (part.Order[3], part.Order[2]);
        body.Parts.Add(mirror);
        CentreMount(body, body.Parts.Count - 1);
        return body.Parts.Count - 1;
    }

    private static BodyRigWear MirrorWear(BodyRigWear wear)
    {
        return wear switch
        {
            BodyRigWear.RArm => BodyRigWear.LArm,
            BodyRigWear.LArm => BodyRigWear.RArm,
            BodyRigWear.RLeg => BodyRigWear.LLeg,
            BodyRigWear.LLeg => BodyRigWear.RLeg,
            BodyRigWear.RFoot => BodyRigWear.LFoot,
            BodyRigWear.LFoot => BodyRigWear.RFoot,
            BodyRigWear.RHand => BodyRigWear.LHand,
            BodyRigWear.LHand => BodyRigWear.RHand,
            _ => wear,
        };
    }

    /// <summary>
    /// Flips every facing left to right. South and north stay in place; east and west trade places, since a
    /// mirrored part seen from the east looks like the original seen from the west.
    /// </summary>
    private static byte[] MirrorPixels(byte[] pixels, int canvas)
    {
        var mirrored = new byte[pixels.Length];
        int[] from = { 0, 1, 3, 2 };
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            for (var y = 0; y < canvas; y++)
            {
                for (var x = 0; x < canvas; x++)
                {
                    Array.Copy(pixels, BodyRigRules.PixelIndex(canvas, from[f], canvas - 1 - x, y),
                        mirrored, BodyRigRules.PixelIndex(canvas, f, x, y), 4);
                }
            }
        }

        return mirrored;
    }

    /// <summary>Takes a part away; what hung from it hangs from its parent.</summary>
    public static void Remove(BodyRigData body, int index)
    {
        var parent = body.Parts[index].Parent;
        body.Parts.RemoveAt(index);
        foreach (var part in body.Parts)
        {
            if (part.Parent == index)
                part.Parent = parent;

            if (part.Parent > index)
                part.Parent--;
        }

        body.Anchors.RemoveAll(a => a.Part == index);
        foreach (var anchor in body.Anchors)
        {
            if (anchor.Part > index)
                anchor.Part--;
        }
    }

    /// <summary>Whether a part can be attached to another: not to itself or to what hangs from it.</summary>
    public static bool CanAttach(BodyRigData body, int index, int parent)
    {
        for (var steps = 0; parent >= 0 && steps <= body.Parts.Count; steps++)
        {
            if (parent == index)
                return false;

            parent = body.Parts[parent].Parent;
        }

        return true;
    }

    /// <summary>Moves a part to another place in the list and returns its new index.</summary>
    /// <param name="to">The index it goes before, counted with the part still in its place.</param>
    public static int Reorder(BodyRigData body, int index, int to)
    {
        var order = new List<int>();
        for (var i = 0; i < body.Parts.Count; i++)
        {
            if (i != index)
                order.Add(i);
        }

        order.Insert(Math.Clamp(to > index ? to - 1 : to, 0, order.Count), index);
        var parts = new List<BodyRigPart>(body.Parts);
        for (var i = 0; i < order.Count; i++)
        {
            body.Parts[i] = parts[order[i]];
        }

        foreach (var part in body.Parts)
        {
            if (part.Parent >= 0)
                part.Parent = order.IndexOf(part.Parent);
        }

        foreach (var anchor in body.Anchors)
        {
            if (anchor.Part >= 0)
                anchor.Part = order.IndexOf(anchor.Part);
        }

        return order.IndexOf(index);
    }

    /// <summary>
    /// Changes the canvas size, keeping every part's art where it was relative to the frame. Growing puts the
    /// frame at the bottom middle, where a human stands; shrinking keeps what lies inside the frame.
    /// </summary>
    public static void Resize(BodyRigData body, int canvas)
    {
        if (canvas == body.Canvas)
            return;

        var growing = canvas > body.Canvas;
        var frameX = growing ? (canvas - BodyRigRules.FrameSize) / 2 : 0;
        var frameY = growing ? canvas - BodyRigRules.FrameSize : 0;
        foreach (var part in body.Parts)
        {
            part.Pixels = Shift(part.Pixels, body.Canvas, canvas, frameX - body.FrameX, frameY - body.FrameY);
        }

        foreach (var anchor in body.Anchors)
        {
            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                anchor.X[f] = Math.Clamp(anchor.X[f], -canvas, canvas);
                anchor.Y[f] = Math.Clamp(anchor.Y[f], -canvas, canvas);
            }
        }

        body.Canvas = canvas;
        body.FrameX = frameX;
        body.FrameY = frameY;
    }

    /// <summary>Moves the human frame over the canvas, staying inside it.</summary>
    public static void MoveFrame(BodyRigData body, int x, int y)
    {
        body.FrameX = Math.Clamp(x, 0, body.Canvas - BodyRigRules.FrameSize);
        body.FrameY = Math.Clamp(y, 0, body.Canvas - BodyRigRules.FrameSize);
    }

    /// <summary>Copies a sheet of one canvas into a sheet of another, each facing moved by an offset.</summary>
    private static byte[] Shift(byte[] pixels, int from, int to, int dx, int dy)
    {
        var shifted = new byte[BodyRigRules.SheetBytes(to)];
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            for (var y = 0; y < from; y++)
            {
                for (var x = 0; x < from; x++)
                {
                    var tx = x + dx;
                    var ty = y + dy;
                    if (tx < 0 || ty < 0 || tx >= to || ty >= to)
                        continue;

                    Array.Copy(pixels, BodyRigRules.PixelIndex(from, f, x, y), shifted, BodyRigRules.PixelIndex(to, f, tx, ty), 4);
                }
            }
        }

        return shifted;
    }

    /// <summary>Gives a part a kind, and takes from it what that kind can't have.</summary>
    public static void SetKind(BodyRigData body, int index, BodyRigKind kind)
    {
        var part = body.Parts[index];
        Reclothe(part, kind, part.Side);
        part.Kind = kind;
        if (!BodyRigRules.TakesAbilities(kind))
            part.Abilities = BodyRigAbility.None;

        DropStrayAnchors(body);
    }

    public static void SetSide(BodyRigData body, int index, BodyRigSide side)
    {
        var part = body.Parts[index];
        Reclothe(part, part.Kind, side);
        part.Side = side;
    }

    /// <summary>A part about to be another kind or side wears that one's clothing, where it wore its own one's.</summary>
    private static void Reclothe(BodyRigPart part, BodyRigKind kind, BodyRigSide side)
    {
        var old = BodyRigRules.DefaultWear(part.Kind, part.Side);
        var wear = BodyRigRules.DefaultWear(kind, side);
        for (var s = 0; s < part.Wears.Length; s++)
        {
            if (part.Wears[s] == old)
                part.Wears[s] = wear;
        }
    }

    /// <summary>What a garment does on a part.</summary>
    public static StudioDressing Dressing(BodyRigData body, int index, int slot)
    {
        var part = body.Parts[index];
        if (Array.TrueForAll(part.Depth, depth => depth != BodyRigDepth.Body))
            return StudioDressing.Unreachable;

        var wear = part.Wears[slot];
        if (wear == BodyRigWear.None)
            return StudioDressing.Bare;

        if (!BodyRigRules.Covers(slot, wear))
            return StudioDressing.Uncovered;

        if (Twin(body, index, slot) >= 0)
            return StudioDressing.Near;

        return Array.TrueForAll(part.Depth, depth => depth == BodyRigDepth.Body) ? StudioDressing.Worn : StudioDressing.Partly;
    }

    /// <summary>The earlier part that wears the same cloth, or -1.</summary>
    public static int Twin(BodyRigData body, int index, int slot)
    {
        return body.Parts.FindIndex(0, index, other => other.Wears[slot] == body.Parts[index].Wears[slot]
                                                       && Array.Exists(other.Depth, depth => depth == BodyRigDepth.Body));
    }

    public static void SetAbility(BodyRigData body, int index, BodyRigAbility ability, bool on)
    {
        var part = body.Parts[index];
        part.Abilities = on ? part.Abilities | ability : part.Abilities & ~ability;
        DropStrayAnchors(body);
    }

    /// <summary>Gives a part a gear mount of a type, or none, with the gear in the middle of the part's art.</summary>
    public static void SetMount(BodyRigData body, int index, string type)
    {
        body.Parts[index].Mount = type;
        if (body.GetAnchor(BodyRigAnchorSlot.Mount, index) == null)
            CentreMount(body, index);

        DropStrayAnchors(body);
    }

    private static void CentreMount(BodyRigData body, int index)
    {
        if (body.Parts[index].Mount.Length == 0)
            return;

        var anchor = Anchor(body, BodyRigAnchorSlot.Mount, index);
        var frame = new Vector2(body.FrameX, body.FrameY) + new Vector2(BodyRigRules.FrameSize, BodyRigRules.FrameSize) / 2;
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            var offset = (Centre(body, index, f) ?? frame) - frame;
            anchor.X[f] = (int) MathF.Round(offset.X);
            anchor.Y[f] = (int) MathF.Round(offset.Y);
        }
    }

    /// <summary>A part's anchors go with its ability to hold and its gear mount.</summary>
    private static void DropStrayAnchors(BodyRigData body)
    {
        body.Anchors.RemoveAll(a => BodyRigRules.IsPartAnchor(a.Slot) && !BodyRigRules.TakesAnchor(body.Parts[a.Part], a.Slot));
    }

    /// <summary>The anchor for a slot, a held item or a gear mount, added if the body has none.</summary>
    public static BodyRigAnchor Anchor(BodyRigData body, BodyRigAnchorSlot slot, int part)
    {
        if (body.GetAnchor(slot, part) is { } anchor)
            return anchor;

        anchor = new BodyRigAnchor { Slot = slot, Part = part };
        body.Anchors.Add(anchor);
        return anchor;
    }

    /// <summary>Where the middle of a part's art is in a facing, in pixels; null when it draws nothing there.</summary>
    public static Vector2? Centre(BodyRigData body, int index, int facing)
    {
        long sumX = 0, sumY = 0, count = 0;
        for (var y = 0; y < body.Canvas; y++)
        {
            for (var x = 0; x < body.Canvas; x++)
            {
                if (!BodyRigRules.Opaque(body.Parts[index], body.Canvas, facing, x, y))
                    continue;

                sumX += x;
                sumY += y;
                count++;
            }
        }

        return count == 0 ? null : new Vector2(sumX / (float) count + 0.5f, sumY / (float) count + 0.5f);
    }
}

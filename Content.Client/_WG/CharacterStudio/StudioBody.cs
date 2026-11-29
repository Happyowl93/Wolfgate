using System.Linq;
using System.Numerics;
using Content.Client._WG.BodyRig;
using Content.Shared._WG.BodyRig;

namespace Content.Client._WG.CharacterStudio;

/// <summary>What a garment does on a part of a body.</summary>
public enum StudioDressing : byte
{
    Worn,

    /// <summary>Worn, but not in the facings where the part draws behind the body or over clothing.</summary>
    Partly,

    /// <summary>Worn, as another part does too: each has the whole cloth.</summary>
    Shared,

    /// <summary>The cloth of the garment's legs is wrapped around it.</summary>
    Wrapped,

    /// <summary>The garment has nothing on the human part this wears.</summary>
    Uncovered,

    /// <summary>It wears nothing, and clothing is cut away where it lies.</summary>
    Bare,

    /// <summary>It wears nothing, and clothing goes over it as if it weren't there.</summary>
    Under,

    /// <summary>It never draws with the body, so clothing can't reach it.</summary>
    Unreachable,
}

/// <summary>What the studio does to a body. Parts are told apart by index, so whatever moves them renumbers parents and anchors.</summary>
public static partial class StudioBody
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

    /// <summary>A part and everything that hangs from it, the part first.</summary>
    public static List<int> Subtree(BodyRigData body, int index)
    {
        var parts = new List<int> { index };
        for (var i = 0; i < parts.Count; i++)
        {
            for (var p = 0; p < body.Parts.Count; p++)
            {
                if (body.Parts[p].Parent == parts[i] && !parts.Contains(p))
                    parts.Add(p);
            }
        }

        return parts;
    }

    /// <summary>A part with everything that hangs from it as a body of its own, to keep or to add to another.</summary>
    public static BodyRigData Extract(BodyRigData body, int index)
    {
        var parts = Subtree(body, index);
        var loose = new BodyRigData { Canvas = body.Canvas, FrameX = body.FrameX, FrameY = body.FrameY };
        foreach (var part in parts)
        {
            var copy = body.Parts[part].Clone();
            copy.Parent = part == index ? -1 : parts.IndexOf(copy.Parent);
            loose.Parts.Add(copy);
        }

        foreach (var anchor in body.Anchors)
        {
            if (!BodyRigRules.IsPartAnchor(anchor.Slot) || !parts.Contains(anchor.Part))
                continue;

            var copy = anchor.Clone();
            copy.Part = parts.IndexOf(anchor.Part);
            loose.Anchors.Add(copy);
        }

        ExtractFrames(body, loose, parts);
        return loose;
    }

    /// <summary>
    /// Adds another body's parts to this one, over what is there, their frames in the same place and those attached
    /// to nothing attached to a part. A second torso or head becomes decoration. Returns where the first one went.
    /// </summary>
    public static int Graft(BodyRigData body, BodyRigData loose, int parent)
    {
        loose = StudioDocument.Copy(loose);
        var first = body.Parts.Count;
        var torso = BodyRigRules.Count(body, BodyRigKind.Torso) > 0;
        var head = BodyRigRules.Count(body, BodyRigKind.Head) > 0;
        Renumber(loose);
        Renumber(body);
        foreach (var part in loose.Parts)
        {
            var copy = part.Clone();
            copy.Pixels = Shift(part.Pixels, loose.Canvas, body.Canvas, body.FrameX - loose.FrameX, body.FrameY - loose.FrameY);
            copy.Parent = part.Parent >= 0 ? part.Parent + first : first == 0 ? -1 : Math.Clamp(parent, 0, first - 1);
            if (copy.Kind == BodyRigKind.Torso && torso || copy.Kind == BodyRigKind.Head && head)
                copy.Kind = BodyRigKind.None;

            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                copy.Order[f] += first;
            }

            body.Parts.Add(copy);
        }

        foreach (var anchor in loose.Anchors)
        {
            if (!BodyRigRules.IsPartAnchor(anchor.Slot))
                continue;

            var copy = anchor.Clone();
            copy.Part += first;
            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                copy.X[f] = Math.Clamp(copy.X[f], -body.Canvas, body.Canvas);
                copy.Y[f] = Math.Clamp(copy.Y[f], -body.Canvas, body.Canvas);
            }

            body.Anchors.Add(copy);
        }

        GraftFrames(body, loose, first);
        return first;
    }

    /// <summary>
    /// Adds a species marking's parts right over the limb they belong on and attached to it, moved to where that limb
    /// is now. Returns the first of them.
    /// </summary>
    /// <param name="picked">The part picked, taken for the limb if it is one like it, or -1.</param>
    /// <param name="cut">Whether some of the art lies off the canvas.</param>
    public static int AddMarking(BodyRigData body, BodyRigMarking marking, int picked, out bool cut)
    {
        bool Fits(BodyRigPart part) => part.Kind == marking.Kind && part.Side == marking.Side;

        var limb = picked >= 0 && Fits(body.Parts[picked]) ? picked : body.Parts.FindIndex(Fits);
        var by = new Vector2i[BodyRigRules.Facings];
        for (var f = 0; f < by.Length; f++)
        {
            by[f] = new Vector2i(body.FrameX - marking.Loose.FrameX, body.FrameY - marking.Loose.FrameY);
            if (limb >= 0 && Corners(body.Parts[limb].Pixels, body.Canvas, f) is { } now
                && Corners(marking.Limb, marking.Loose.Canvas, f) is { } was)
            {
                by[f] += (now.Min + now.Max - was.Min - was.Max - by[f] * 2) / 2;
            }
        }

        var on = limb >= 0 ? limb : Math.Max(0, body.Parts.FindIndex(part => part.Kind == BodyRigKind.Torso));
        // A body without any parts has none to put it on yet.
        if (body.Parts.Count == 0)
            on = -1;

        var under = new List<BodyRigPart>();
        if (on >= 0)
            under.Add(body.Parts[on]);
        if (marking.Legs)
            under.AddRange(body.Parts.FindAll(part => part.Kind is BodyRigKind.Leg or BodyRigKind.Foot));

        var first = body.Parts.Count;
        var step = marking.Loose.Parts.Count + 1;
        var top = new int[BodyRigRules.Facings];
        Renumber(body);
        for (var f = 0; f < top.Length; f++)
        {
            foreach (var part in body.Parts)
            {
                part.Order[f] *= step;
            }

            top[f] = under.Count > 0 ? under.Max(part => part.Order[f]) : 0;
        }

        cut = false;
        foreach (var loose in marking.Loose.Parts)
        {
            var part = loose.Clone();
            part.Parent = on;
            part.Pixels = Shift(loose.Pixels, marking.Loose.Canvas, body.Canvas, f => by[f]);
            cut |= Drawn(part.Pixels) < Drawn(loose.Pixels);
            for (var f = 0; f < top.Length; f++)
            {
                part.Order[f] = ++top[f];
            }

            body.Parts.Add(part);
        }

        Renumber(body);
        return first;
    }

    private static int Drawn(byte[] pixels)
    {
        var count = 0;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
                count++;
        }

        return count;
    }

    /// <summary>The corners of what a sheet has in one facing, or null when that is nothing.</summary>
    private static (Vector2i Min, Vector2i Max)? Corners(byte[] pixels, int canvas, int facing)
    {
        int left = canvas, top = canvas, right = -1, bottom = -1;
        for (var y = 0; y < canvas; y++)
        {
            for (var x = 0; x < canvas; x++)
            {
                if (pixels[BodyRigRules.PixelIndex(canvas, facing, x, y) + 3] == 0)
                    continue;

                (left, right) = (Math.Min(left, x), Math.Max(right, x));
                (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
            }
        }

        return right < 0 ? null : (new Vector2i(left, top), new Vector2i(right, bottom));
    }

    /// <summary>Whether another body's parts would lose art off this one's canvas, were they added to it.</summary>
    public static bool Outgrows(BodyRigData body, BodyRigData loose)
    {
        var dx = body.FrameX - loose.FrameX;
        var dy = body.FrameY - loose.FrameY;
        foreach (var part in loose.Parts)
        {
            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                for (var y = 0; y < loose.Canvas; y++)
                {
                    for (var x = 0; x < loose.Canvas; x++)
                    {
                        if (BodyRigRules.Opaque(part, loose.Canvas, f, x, y)
                            && (x + dx < 0 || y + dy < 0 || x + dx >= body.Canvas || y + dy >= body.Canvas))
                            return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Numbers the draw orders from 0 up in every facing, changing nothing about what draws over what.</summary>
    private static void Renumber(BodyRigData body)
    {
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            var order = new List<int>();
            for (var i = 0; i < body.Parts.Count; i++)
            {
                order.Add(i);
            }

            order.Sort((a, b) =>
            {
                var by = body.Parts[a].Order[f].CompareTo(body.Parts[b].Order[f]);
                return by != 0 ? by : a.CompareTo(b);
            });
            for (var i = 0; i < order.Count; i++)
            {
                body.Parts[order[i]].Order[f] = i;
            }
        }
    }

    /// <summary>
    /// Adds a copy of a part and all that hangs from it, each right under the one it copies and set off from it, so
    /// that it can be seen and dragged from there. Returns the copy.
    /// </summary>
    /// <param name="name">What a copy is called, by what it copies.</param>
    public static int Duplicate(BodyRigData body, int index, Func<string, string> name)
    {
        var originals = Subtree(body, index);
        var parent = body.Parts[index].Parent;
        var first = Graft(body, Extract(body, index), Math.Max(0, parent));
        body.Parts[first].Parent = parent;
        var copies = new List<int>();
        for (var i = 0; i < originals.Count; i++)
        {
            copies.Add(first + i);
        }

        SetUnder(body, originals, copies, name);
        Move(body, copies, CopyOffset(body, copies));
        return first;
    }

    /// <summary>
    /// Adds the twin of a part and all that hangs from it on the other side: art flipped, east and west swapped, left
    /// and right swapped. Returns the twin.
    /// </summary>
    /// <param name="name">What a twin is called, by what it mirrors.</param>
    public static int Mirror(BodyRigData body, int index, Func<string, string> name)
    {
        var originals = Subtree(body, index);
        var parent = body.Parts[index].Parent;
        var first = Graft(body, Extract(body, index), Math.Max(0, parent));
        body.Parts[first].Parent = parent;
        var twins = new List<int>();
        for (var i = 0; i < originals.Count; i++)
        {
            twins.Add(first + i);
        }

        SetUnder(body, originals, twins, name);
        foreach (var twin in twins)
        {
            var part = body.Parts[twin];
            part.Side = part.Side switch
            {
                BodyRigSide.Left => BodyRigSide.Right,
                BodyRigSide.Right => BodyRigSide.Left,
                _ => part.Side,
            };
            for (var s = 0; s < part.Wears.Length; s++)
            {
                part.Wears[s] = BodyRigRules.OtherSide(part.Wears[s]);
            }

            part.Pixels = MirrorPixels(part.Pixels, body);
            MirrorFrames(body, twin);
            (part.Depth[2], part.Depth[3]) = (part.Depth[3], part.Depth[2]);
            (part.Order[2], part.Order[3]) = (part.Order[3], part.Order[2]);
            foreach (var anchor in body.Anchors)
            {
                if (anchor.Part != twin)
                    continue;

                (anchor.X[2], anchor.X[3]) = (anchor.X[3], anchor.X[2]);
                (anchor.Y[2], anchor.Y[3]) = (anchor.Y[3], anchor.Y[2]);
                for (var f = 0; f < BodyRigRules.Facings; f++)
                {
                    anchor.X[f] = -anchor.X[f];
                }
            }
        }

        // Where a part was the near one it is the far one now, so its facings' orders were swapped above.
        Renumber(body);
        return first;
    }

    /// <summary>Names copies and draws each right under the part it copies.</summary>
    private static void SetUnder(BodyRigData body, List<int> originals, List<int> copies, Func<string, string> name)
    {
        Renumber(body);
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            foreach (var part in body.Parts)
            {
                part.Order[f] = part.Order[f] * 2 + 1;
            }

            for (var i = 0; i < copies.Count; i++)
            {
                body.Parts[copies[i]].Order[f] = body.Parts[originals[i]].Order[f] - 1;
            }
        }

        Renumber(body);
        foreach (var copy in copies)
        {
            body.Parts[copy].Name = BodyRigRules.CleanName(name(body.Parts[copy].Name));
        }
    }

    /// <summary>
    /// A move in one facing as every facing sees it: the opposite one sees it mirrored, and from a quarter turn away
    /// only its height can be seen.
    /// </summary>
    public static Vector2i Seen(Vector2i by, int from, int facing)
    {
        return facing == from ? by : facing == (from ^ 1) ? new Vector2i(-by.X, by.Y) : new Vector2i(0, by.Y);
    }

    /// <summary>Moves parts by so many pixels in each facing, with the items they hold and the gear on them.</summary>
    public static void Move(BodyRigData body, List<int> parts, Vector2i[] by)
    {
        foreach (var index in parts)
        {
            body.Parts[index].Pixels = Shift(body.Parts[index].Pixels, body.Canvas, by);
            MoveAnchors(body, index, by);
            MoveRedrawn(body, index, by);
        }
    }

    /// <summary>Moves where a part holds items and carries gear.</summary>
    public static void MoveAnchors(BodyRigData body, int index, Vector2i[] by)
    {
        // Items go to the first anchor on their side, so a further hand gets none that would take them from the first.
        var side = body.Parts[index].Side;
        if (body.Parts.FindIndex(p => p.Side == side && BodyRigRules.Can(p, BodyRigAbility.Holds)) == index)
            Anchor(body, BodyRigAnchorSlot.Hand, index);

        foreach (var anchor in body.Anchors)
        {
            if (!BodyRigRules.IsPartAnchor(anchor.Slot) || anchor.Part != index)
                continue;

            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                anchor.X[f] = Math.Clamp(anchor.X[f] + by[f].X, -body.Canvas, body.Canvas);
                anchor.Y[f] = Math.Clamp(anchor.Y[f] + by[f].Y, -body.Canvas, body.Canvas);
            }
        }
    }

    /// <summary>How far a copy is set off from what it copies: down and away from the torso, where the canvas has room.</summary>
    private static Vector2i[] CopyOffset(BodyRigData body, List<int> parts)
    {
        var down = new[] { 2, -2, 0 };
        var height = 0;
        foreach (var dy in down)
        {
            height = dy;
            var fits = true;
            for (var f = 0; f < BodyRigRules.Facings; f++)
            {
                fits &= Fits(body, parts, f, new Vector2i(0, dy));
            }

            if (fits)
                break;
        }

        var torso = body.Parts.FindIndex(part => part.Kind == BodyRigKind.Torso);
        var offset = new Vector2i[BodyRigRules.Facings];
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            offset[f] = new Vector2i(0, height);
            if (f > 1 || torso < 0 || Centre(body, torso, f) is not { } middle || Centre(body, parts[0], f) is not { } centre)
                continue;

            var aside = new Vector2i(MathF.Sign(MathF.Round(centre.X - middle.X)), height);
            if (Fits(body, parts, f, aside))
                offset[f] = aside;
        }

        return offset;
    }

    /// <summary>Whether parts can be moved in a facing without losing any of their art off the canvas.</summary>
    private static bool Fits(BodyRigData body, List<int> parts, int facing, Vector2i by)
    {
        foreach (var index in parts)
        {
            for (var y = 0; y < body.Canvas; y++)
            {
                for (var x = 0; x < body.Canvas; x++)
                {
                    if (BodyRigRules.Opaque(body.Parts[index], body.Canvas, facing, x, y)
                        && (x + by.X < 0 || y + by.Y < 0 || x + by.X >= body.Canvas || y + by.Y >= body.Canvas))
                        return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Flips every facing left to right about the middle of the body. South and north stay in place; east and west
    /// trade places, since a mirrored part seen from the east looks like the original seen from the west.
    /// </summary>
    private static byte[] MirrorPixels(byte[] pixels, BodyRigData body)
    {
        var canvas = body.Canvas;
        var mirrored = new byte[pixels.Length];
        int[] from = { 0, 1, 3, 2 };
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            // The front and back of a human are an odd number of pixels wide, about column 15 of the frame; the two
            // side views mirror each other about the frame's middle.
            var axis = body.FrameX * 2 + BodyRigRules.FrameSize - (f < 2 ? 2 : 1);
            for (var y = 0; y < canvas; y++)
            {
                for (var x = 0; x < canvas; x++)
                {
                    if (axis - x >= 0 && axis - x < canvas)
                        Array.Copy(pixels, BodyRigRules.PixelIndex(canvas, from[f], axis - x, y), mirrored, BodyRigRules.PixelIndex(canvas, f, x, y), 4);
                }
            }
        }

        return mirrored;
    }

    /// <summary>Takes a part away; what hung from it hangs from its parent.</summary>
    public static void Remove(BodyRigData body, int index)
    {
        var parent = body.Parts[index].Parent;
        RemoveFromFrames(body, index);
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

        ReorderFrames(body, order);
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

        ResizeFrames(body, canvas, frameX - body.FrameX, frameY - body.FrameY);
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

    /// <summary>Moves each facing of a sheet by its own offset.</summary>
    private static byte[] Shift(byte[] pixels, int canvas, Vector2i[] by)
    {
        return Shift(pixels, canvas, canvas, f => by[f]);
    }

    /// <summary>Copies a sheet of one canvas into a sheet of another, each facing moved by an offset.</summary>
    private static byte[] Shift(byte[] pixels, int from, int to, int dx, int dy)
    {
        return Shift(pixels, from, to, _ => new Vector2i(dx, dy));
    }

    private static byte[] Shift(byte[] pixels, int from, int to, Func<int, Vector2i> by)
    {
        var shifted = new byte[BodyRigRules.SheetBytes(to)];
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            for (var y = 0; y < from; y++)
            {
                for (var x = 0; x < from; x++)
                {
                    var tx = x + by(f).X;
                    var ty = y + by(f).Y;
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

        if (wear == BodyRigWear.Under)
            return StudioDressing.Under;

        if (!BodyRigRules.Covers(slot, wear))
            return StudioDressing.Uncovered;

        if (wear == BodyRigWear.Wrap)
            return StudioDressing.Wrapped;

        if (Twin(body, index, slot) >= 0)
            return StudioDressing.Shared;

        return Array.TrueForAll(part.Depth, depth => depth == BodyRigDepth.Body) ? StudioDressing.Worn : StudioDressing.Partly;
    }

    /// <summary>Another part that wears the same cloth, or -1.</summary>
    public static int Twin(BodyRigData body, int index, int slot)
    {
        var part = body.Parts[index];
        return body.Parts.FindIndex(other => other != part && other.Wears[slot] == part.Wears[slot]
                                             && Array.Exists(other.Depth, depth => depth == BodyRigDepth.Body));
    }

    /// <summary>
    /// Dresses a part in every garment at once, and the hands and feet on it with it: those of the limb it is dressed
    /// as, or none when it goes bare or under.
    /// </summary>
    public static void Dress(BodyRigData body, int index, BodyRigWear wear)
    {
        body.Parts[index].WearAll(wear);
        BodyRigWear? tips = wear switch
        {
            BodyRigWear.LArm => BodyRigWear.LHand,
            BodyRigWear.RArm => BodyRigWear.RHand,
            BodyRigWear.LLeg => BodyRigWear.LFoot,
            BodyRigWear.RLeg => BodyRigWear.RFoot,
            BodyRigWear.None or BodyRigWear.Under => wear,
            _ => null,
        };

        foreach (var tip in Tips(body, index))
        {
            if (tips is { } worn)
                body.Parts[tip].WearAll(worn);
        }
    }

    /// <summary>Dresses a part, and the hands and feet on it, as a human's of their kind and side.</summary>
    public static void DressByKind(BodyRigData body, int index)
    {
        foreach (var part in Tips(body, index).Append(index))
        {
            body.Parts[part].WearAll(BodyRigRules.DefaultWear(body.Parts[part].Kind, body.Parts[part].Side));
        }
    }

    /// <summary>Dresses every part as a human's of its kind and side. Decoration stays as it is.</summary>
    public static void DressAll(BodyRigData body)
    {
        foreach (var part in body.Parts)
        {
            if (part.Kind != BodyRigKind.None)
                part.WearAll(BodyRigRules.DefaultWear(part.Kind, part.Side));
        }
    }

    /// <summary>What a part and the hands and feet on it wear in every garment, if they are dressed as one.</summary>
    public static BodyRigWear? DressedAs(BodyRigData body, int index)
    {
        return MixedGarments(body.Parts[index]).Count == 0 && OddTips(body, index).Count == 0 ? MainWear(body.Parts[index]) : null;
    }

    /// <summary>The hands and feet on a part that dressing it as it is now would change.</summary>
    public static List<int> OddTips(BodyRigData body, int index)
    {
        var copy = StudioDocument.Copy(body);
        Dress(copy, index, MainWear(body.Parts[index]));
        return Tips(body, index).FindAll(i => !copy.Parts[i].Wears.SequenceEqual(body.Parts[i].Wears));
    }

    /// <summary>The garments to tell apart on a part that wears them differently, none if it doesn't.</summary>
    public static List<int> MixedGarments(BodyRigPart part)
    {
        var garments = Garments(part);
        return garments.Exists(s => part.Wears[s] != part.Wears[garments[0]]) ? garments : new List<int>();
    }

    /// <summary>
    /// Dresses a part in one garment. What wraps it does so in every garment that can, as the part would be naked in
    /// a suit that hides the uniform wrapped around it.
    /// </summary>
    public static void DressGarment(BodyRigPart part, int slot, BodyRigWear wear)
    {
        part.Wears[slot] = wear;
        if (wear != BodyRigWear.Wrap || !BodyRigRules.Covers(slot, wear))
            return;

        for (var s = 0; s < part.Wears.Length; s++)
        {
            if (BodyRigRules.Covers(s, wear))
                part.Wears[s] = wear;
        }
    }

    private static BodyRigWear MainWear(BodyRigPart part)
    {
        return part.Wears[Garments(part)[0]];
    }

    /// <summary>The garments that have something for a part of its kind or as it is dressed, or that it goes under; all if none do.</summary>
    private static List<int> Garments(BodyRigPart part)
    {
        var usual = BodyRigRules.DefaultWear(part.Kind, part.Side);
        var all = Enumerable.Range(0, part.Wears.Length).ToList();
        var some = all.FindAll(s =>
            part.Wears[s] == BodyRigWear.Under || BodyRigRules.Covers(s, usual) || BodyRigRules.Covers(s, part.Wears[s]));
        return some.Count > 0 ? some : all;
    }

    /// <summary>The hands and feet that end a limb: those that hang from it with no other limb in between.</summary>
    private static List<int> Tips(BodyRigData body, int index)
    {
        return Enumerable.Range(0, body.Parts.Count)
            .Where(i => body.Parts[i].Kind is BodyRigKind.Hand or BodyRigKind.Foot && BodyRigRules.Bearer(body, i) == index)
            .ToList();
    }

    /// <summary>The middle of all that is drawn in a facing, at the height of the canvas' own; null for nothing.</summary>
    public static Vector2? Middle(BodyRigData body, int facing)
    {
        int left = body.Canvas, right = -1;
        foreach (var part in body.Parts)
        {
            for (var i = 0; i < body.Canvas * body.Canvas; i++)
            {
                if (!BodyRigRules.Opaque(part, body.Canvas, facing, i % body.Canvas, i / body.Canvas))
                    continue;

                left = Math.Min(left, i % body.Canvas);
                right = Math.Max(right, i % body.Canvas);
            }
        }

        return right < 0 ? null : new Vector2((left + right + 1) / 2, body.Canvas / 2f);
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

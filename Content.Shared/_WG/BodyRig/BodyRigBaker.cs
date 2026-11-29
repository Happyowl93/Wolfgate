namespace Content.Shared._WG.BodyRig;

/// <summary>A body drawn out for the sprite: three composites, a mask per part and a clothing map per warped slot.</summary>
public sealed class BodyRigBaked
{
    public int Canvas;

    /// <summary>Sheets (as a part's) of the parts behind everything, of the body under clothing, and over clothing.</summary>
    public byte[] Behind = Array.Empty<byte>();

    public byte[] Body = Array.Empty<byte>();

    public byte[] Front = Array.Empty<byte>();

    /// <summary>Per showing part with a role: white where that part is what shows.</summary>
    public readonly Dictionary<int, byte[]> Masks = new();

    /// <summary>Per entry of <see cref="BodyRigRules.WarpedSlots"/>: its displacement map sheet.</summary>
    public byte[][] Maps = Array.Empty<byte[]>();

    /// <summary>How many garment pixels one canvas pixel is: 1, or 2 on a 64 canvas.</summary>
    public int Scale => Canvas / BodyRigRules.FrameSize;
}

/// <summary>
/// Turns a body into what the sprite draws. The clothing maps are a port of build_map in
/// Tools/_WG/BodyRig/rig.py; see Docs/_WG/BodyRig/DESIGN.md, "Making a map".
/// </summary>
public static class BodyRigBaker
{
    /// <summary>How far an extra part (a second pair of arms) wears cloth beyond its human part.</summary>
    public const int ExtraReach = 1;

    /// <summary>How far to look for cloth when the pixel a part should wear is hidden behind another human part.</summary>
    public const int InpaintReach = 4;

    private const int Frame = BodyRigRules.FrameSize;

    public static BodyRigBaked Bake(BodyRigData rig, BodyRigHuman human, ulong present)
    {
        var canvas = rig.Canvas;
        var baked = new BodyRigBaked
        {
            Canvas = canvas,
            Behind = new byte[BodyRigRules.SheetBytes(canvas)],
            Body = new byte[BodyRigRules.SheetBytes(canvas)],
            Front = new byte[BodyRigRules.SheetBytes(canvas)],
            Maps = new byte[BodyRigRules.WarpedSlots.Length][],
        };

        for (var s = 0; s < baked.Maps.Length; s++)
        {
            baked.Maps[s] = new byte[BodyRigRules.SheetBytes(canvas)];
        }

        var showing = BodyRigRules.Showing(rig, present);
        for (var i = 0; i < rig.Parts.Count; i++)
        {
            if (showing[i] && rig.Parts[i].Kind != BodyRigKind.None)
                baked.Masks[i] = new byte[BodyRigRules.SheetBytes(canvas)];
        }

        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            var behind = Ordered(rig, showing, f, BodyRigDepth.Behind);
            var body = Ordered(rig, showing, f, BodyRigDepth.Body);
            var front = Ordered(rig, showing, f, BodyRigDepth.Front);
            Composite(rig, behind, f, baked.Behind);
            Composite(rig, body, f, baked.Body);
            Composite(rig, front, f, baked.Front);

            var stack = new List<int>(behind);
            stack.AddRange(body);
            stack.AddRange(front);
            var top = Owners(rig, stack, f);
            for (var i = 0; i < top.Length; i++)
            {
                if (top[i] < 0 || !baked.Masks.TryGetValue(top[i], out var mask))
                    continue;

                var at = BodyRigRules.PixelIndex(canvas, f, i % canvas, i / canvas);
                mask[at] = mask[at + 1] = mask[at + 2] = mask[at + 3] = 255;
            }

            BuildMaps(rig, human, body, f, baked);
        }

        return baked;
    }

    /// <summary>The showing parts at a depth in a facing, back to front.</summary>
    private static List<int> Ordered(BodyRigData rig, bool[] showing, int facing, BodyRigDepth depth)
    {
        var parts = new List<int>();
        for (var i = 0; i < rig.Parts.Count; i++)
        {
            if (showing[i] && rig.Parts[i].Depth[facing] == depth)
                parts.Add(i);
        }

        parts.Sort((a, b) =>
        {
            var order = rig.Parts[a].Order[facing].CompareTo(rig.Parts[b].Order[facing]);
            return order != 0 ? order : a.CompareTo(b);
        });

        return parts;
    }

    /// <summary>Per canvas pixel, which of the parts (drawn in order) is on top, -1 for none.</summary>
    private static int[] Owners(BodyRigData rig, List<int> parts, int facing)
    {
        var canvas = rig.Canvas;
        var owners = new int[canvas * canvas];
        Array.Fill(owners, -1);
        foreach (var part in parts)
        {
            for (var y = 0; y < canvas; y++)
            {
                for (var x = 0; x < canvas; x++)
                {
                    if (BodyRigRules.Opaque(rig.Parts[part], canvas, facing, x, y))
                        owners[y * canvas + x] = part;
                }
            }
        }

        return owners;
    }

    /// <summary>Draws the parts in order over one facing of a sheet, straight alpha.</summary>
    public static void Composite(BodyRigData rig, List<int> parts, int facing, byte[] sheet)
    {
        var canvas = rig.Canvas;
        foreach (var index in parts)
        {
            var pixels = rig.Parts[index].Pixels;
            for (var y = 0; y < canvas; y++)
            {
                for (var x = 0; x < canvas; x++)
                {
                    var at = BodyRigRules.PixelIndex(canvas, facing, x, y);
                    var sa = pixels[at + 3] / 255.0;
                    if (sa <= 0)
                        continue;

                    var da = sheet[at + 3] / 255.0;
                    var a = sa + da * (1 - sa);
                    for (var c = 0; c < 3; c++)
                    {
                        var value = (pixels[at + c] * sa + sheet[at + c] * da * (1 - sa)) / a;
                        sheet[at + c] = (byte) Math.Clamp((int) Math.Round(value), 0, 255);
                    }

                    sheet[at + 3] = (byte) Math.Clamp((int) Math.Round(a * 255), 0, 255);
                }
            }
        }
    }

    private static void BuildMaps(BodyRigData rig, BodyRigHuman human, List<int> order, int facing, BodyRigBaked baked)
    {
        var canvas = rig.Canvas;
        var scale = baked.Scale;
        var size = canvas * canvas;

        // The parts the slot sees, and the distance from every canvas pixel to each one's shown pixels. Kept from
        // slot to slot, as they are mostly the same.
        List<int> kept = new();
        var near = Array.Empty<BodyRigDistance.Field>();

        void Keep(List<int> seen)
        {
            if (near.Length > 0 && seen.Count == kept.Count && seen.TrueForAll(kept.Contains))
                return;

            kept = seen;
            var shown = Owners(rig, kept, facing);
            near = new BodyRigDistance.Field[kept.Count];
            for (var k = 0; k < kept.Count; k++)
            {
                var mask = new bool[size];
                for (var i = 0; i < size; i++)
                {
                    mask[i] = shown[i] == kept[k];
                }

                near[k] = BodyRigDistance.Compute(mask, canvas, canvas);
            }
        }

        // Each part's silhouette fitted to a human part's; kept, as most parts wear the same one in every slot.
        var made = new Dictionary<(int, BodyRigWear), (int[] X, int[] Y)?>();

        (int[] X, int[] Y)? FitTo(int index, BodyRigWear wear)
        {
            if (wear == BodyRigWear.None)
                return null;

            if (made.TryGetValue((index, wear), out var known))
                return known;

            var part = rig.Parts[index];
            var target = new bool[size];
            for (var i = 0; i < size; i++)
            {
                target[i] = BodyRigRules.Opaque(part, canvas, facing, i % canvas, i / canvas);
            }

            var source = new bool[size];
            var humanMask = human.Full[facing][(int) wear - 1];
            for (var y = 0; y < Frame; y++)
            {
                for (var x = 0; x < Frame; x++)
                {
                    source[(y + rig.FrameY) * canvas + x + rig.FrameX] = humanMask[y * Frame + x];
                }
            }

            return made[(index, wear)] = Fit(target, source, canvas);
        }

        for (var s = 0; s < BodyRigRules.WarpedSlots.Length; s++)
        {
            var dresses = BodyRigRules.SlotWears[s];
            var map = baked.Maps[s];

            // Clothing goes over a part under it as if it weren't there.
            Keep(order.FindAll(index => rig.Parts[index].Wears[s] != BodyRigWear.Under));
            var byIndex = new List<int>(kept);
            byIndex.Sort();

            // The first part wearing a human part is its primary and wears all cloth near it; any later one is an extra.
            var primary = new bool[kept.Count];
            var taken = new HashSet<BodyRigWear>();
            foreach (var index in byIndex)
            {
                var wear = rig.Parts[index].Wears[s];
                if (wear != BodyRigWear.None && taken.Add(wear))
                    primary[kept.IndexOf(index)] = true;
            }

            // Every pixel goes to the nearest part within its reach: one wearing nothing keeps only its own pixels
            // (so clothing is cut away there), an extra its own plus a margin where the slot dresses it, a primary
            // everything nearer to it.
            var claim = new int[size];
            var best = new double[size];
            Array.Fill(claim, -1);
            Array.Fill(best, double.PositiveInfinity);
            for (var k = 0; k < kept.Count; k++)
            {
                var wear = rig.Parts[kept[k]].Wears[s];
                double reach;
                if (wear == BodyRigWear.None)
                    reach = 0;
                else if (!primary[k])
                    reach = Array.IndexOf(dresses, wear) >= 0 ? ExtraReach : 0;
                else
                    reach = double.PositiveInfinity;

                for (var i = 0; i < size; i++)
                {
                    var distance = near[k].Distance(i % canvas, i / canvas);
                    if (distance <= reach && distance < best[i])
                    {
                        claim[i] = k;
                        best[i] = distance;
                    }
                }
            }

            for (var k = 0; k < kept.Count; k++)
            {
                var worn = rig.Parts[kept[k]].Wears[s];
                if (FitTo(kept[k], worn) is not { } fitted)
                    continue;

                var p = (int) worn - 1;
                var humanNear = human.Near[facing][p];
                var cell = human.Cell[facing];
                for (var i = 0; i < size; i++)
                {
                    if (claim[i] != k)
                        continue;

                    var sx = fitted.X[i] - rig.FrameX;
                    var sy = fitted.Y[i] - rig.FrameY;
                    if (sx is < 0 or >= Frame || sy is < 0 or >= Frame)
                        continue;

                    var at = sy * Frame + sx;
                    if (!primary[k])
                    {
                        if (humanNear.Distance(sx, sy) > ExtraReach || cell[at] != p)
                            continue;
                    }
                    else if (cell[at] != p)
                    {
                        // The cloth this pixel should wear is hidden behind another human part (a sleeve over the
                        // chest in a side view): take the nearest cloth of this part that does show.
                        if (!human.Full[facing][p][at] || humanNear.Empty || humanNear.Distance(sx, sy) > InpaintReach)
                            continue;

                        var nearest = humanNear.Nearest[at];
                        sx = nearest % Frame;
                        sy = nearest / Frame;
                    }

                    var x = i % canvas;
                    var y = i / canvas;
                    var dx = sx - x / scale;
                    var dy = sy - y / scale;
                    var o = BodyRigRules.PixelIndex(canvas, facing, x, y);
                    map[o] = (byte) (128 + dx);
                    map[o + 1] = (byte) (128 + dy);
                    map[o + 2] = 0;
                    map[o + 3] = 255;
                }
            }
        }
    }

    /// <summary>
    /// For every pixel, the pixel of <paramref name="source"/> it wears when that silhouette is reshaped into
    /// <paramref name="target"/>: rows are spread over rows and each row's span over the matching span; outside the
    /// silhouette a pixel keeps its distance from the edge. Null when either is empty.
    /// </summary>
    public static (int[] X, int[] Y)? Fit(bool[] target, bool[] source, int size)
    {
        if (Rows(target, size) is not { } t || Rows(source, size) is not { } s)
            return null;

        var xs = new int[size * size];
        var ys = new int[size * size];
        for (var y = 0; y < size; y++)
        {
            var row = Math.Clamp(y, t.Top, t.Bottom);
            var sourceRow = Spread(row, t.Top, t.Bottom, s.Top, s.Bottom);
            for (var x = 0; x < size; x++)
            {
                var column = Math.Clamp(x, t.First[row], t.Last[row]);
                var sourceColumn = Spread(column, t.First[row], t.Last[row], s.First[sourceRow], s.Last[sourceRow]);
                xs[y * size + x] = sourceColumn + x - column;
                ys[y * size + x] = sourceRow + y - row;
            }
        }

        return (xs, ys);
    }

    private readonly record struct RowSpans(int Top, int Bottom, int[] First, int[] Last);

    /// <summary>Each row's first and last column, with empty rows inside the silhouette taking the nearest row's.</summary>
    private static RowSpans? Rows(bool[] mask, int size)
    {
        var filled = new List<int>();
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (!mask[y * size + x])
                    continue;

                filled.Add(y);
                break;
            }
        }

        if (filled.Count == 0)
            return null;

        var first = new int[size];
        var last = new int[size];
        int top = filled[0], bottom = filled[^1];
        for (var y = top; y <= bottom; y++)
        {
            var row = filled[0];
            foreach (var candidate in filled)
            {
                if (Math.Abs(candidate - y) < Math.Abs(row - y))
                    row = candidate;
            }

            first[y] = -1;
            for (var x = 0; x < size; x++)
            {
                if (!mask[row * size + x])
                    continue;

                if (first[y] < 0)
                    first[y] = x;

                last[y] = x;
            }
        }

        return new RowSpans(top, bottom, first, last);
    }

    /// <summary>Where a position in start..end falls in sourceStart..sourceEnd, ends meeting ends.</summary>
    private static int Spread(int position, int start, int end, int sourceStart, int sourceEnd)
    {
        if (end == start)
            return (int) Math.Floor((sourceStart + sourceEnd) / 2.0);

        return sourceStart + (int) Math.Floor((double) ((position - start) * (sourceEnd - sourceStart)) / (end - start) + 0.5);
    }
}

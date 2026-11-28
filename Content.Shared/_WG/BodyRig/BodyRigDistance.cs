namespace Content.Shared._WG.BodyRig;

/// <summary>
/// Exact Euclidean distance transform with the nearest pixel, in two passes (Meijster et al.): for every pixel of
/// a grid, how far the nearest set pixel of a mask is and which it is.
/// </summary>
public static class BodyRigDistance
{
    /// <summary>Distance and nearest set pixel of every pixel; <see cref="Nearest"/> is -1 everywhere for an empty mask.</summary>
    public sealed class Field
    {
        public readonly int Width;
        public readonly int Height;

        /// <summary>Squared distance, or <see cref="int.MaxValue"/> with nothing set.</summary>
        public readonly int[] Squared;

        /// <summary>Index (y * width + x) of the nearest set pixel.</summary>
        public readonly int[] Nearest;

        public readonly bool Empty;

        public Field(int width, int height, int[] squared, int[] nearest, bool empty)
        {
            Width = width;
            Height = height;
            Squared = squared;
            Nearest = nearest;
            Empty = empty;
        }

        public double Distance(int x, int y)
        {
            var squared = Squared[y * Width + x];
            return squared == int.MaxValue ? double.PositiveInfinity : Math.Sqrt(squared);
        }
    }

    public static Field Compute(bool[] mask, int width, int height)
    {
        var squared = new int[width * height];
        var nearest = new int[width * height];
        var any = false;
        foreach (var set in mask)
        {
            if (!set)
                continue;

            any = true;
            break;
        }

        if (!any)
        {
            Array.Fill(squared, int.MaxValue);
            Array.Fill(nearest, -1);
            return new Field(width, height, squared, nearest, true);
        }

        // Pass 1: per column, the nearest set row above or below, and how far.
        var infinity = width + height;
        var g = new int[width * height];
        var row = new int[width * height];
        for (var x = 0; x < width; x++)
        {
            var last = -1;
            for (var y = 0; y < height; y++)
            {
                if (mask[y * width + x])
                    last = y;

                g[y * width + x] = last < 0 ? infinity : y - last;
                row[y * width + x] = last;
            }

            last = -1;
            for (var y = height - 1; y >= 0; y--)
            {
                if (mask[y * width + x])
                    last = y;

                if (last >= 0 && last - y < g[y * width + x])
                {
                    g[y * width + x] = last - y;
                    row[y * width + x] = last;
                }
            }
        }

        // Pass 2: per row, the lower envelope of the parabolas the columns give.
        var sites = new int[width];
        var starts = new int[width];
        for (var y = 0; y < height; y++)
        {
            var count = 0;
            sites[0] = 0;
            starts[0] = 0;
            for (var u = 1; u < width; u++)
            {
                while (count >= 0 && F(starts[count], sites[count], g, y, width) > F(starts[count], u, g, y, width))
                {
                    count--;
                }

                if (count < 0)
                {
                    count = 0;
                    sites[0] = u;
                    starts[0] = 0;
                }
                else
                {
                    var w = 1 + Sep(sites[count], u, g, y, width);
                    if (w < width)
                    {
                        count++;
                        sites[count] = u;
                        starts[count] = w;
                    }
                }
            }

            for (var u = width - 1; u >= 0; u--)
            {
                var site = sites[count];
                var gy = g[y * width + site];
                var i = y * width + u;
                if (gy >= infinity)
                {
                    squared[i] = int.MaxValue;
                    nearest[i] = -1;
                }
                else
                {
                    squared[i] = (u - site) * (u - site) + gy * gy;
                    nearest[i] = row[y * width + site] * width + site;
                }

                if (u == starts[count] && count > 0)
                    count--;
            }
        }

        return new Field(width, height, squared, nearest, false);
    }

    private static long F(int x, int i, int[] g, int y, int width)
    {
        long gi = g[y * width + i];
        return (long) (x - i) * (x - i) + gi * gi;
    }

    private static int Sep(int i, int u, int[] g, int y, int width)
    {
        long gu = g[y * width + u];
        long gi = g[y * width + i];
        var numerator = (long) u * u - (long) i * i + gu * gu - gi * gi;
        var denominator = 2L * (u - i);
        var quotient = numerator / denominator;
        if (numerator % denominator != 0 && numerator < 0)
            quotient--;

        return (int) quotient;
    }
}

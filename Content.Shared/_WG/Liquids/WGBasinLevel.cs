using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Map;

namespace Content.Shared._WG.Liquids;

/// <summary>One reagent unit covers a square metre to a depth of one millimetre.</summary>
public static class WGBasinLevel
{
    /// <summary>Waterline in metres relative to the rim. A lower bed fills first.</summary>
    public static double Surface(IEnumerable<int> beds, FixedPoint2 volume)
    {
        var deepest = 0;
        var shallowest = int.MaxValue;
        var count = 0;
        foreach (var bed in beds)
        {
            deepest = Math.Max(deepest, bed);
            shallowest = Math.Min(shallowest, bed);
            count++;
        }

        if (count == 0)
            return 0f;
        if (deepest == shallowest)
            return Math.Min(0, volume.Value / (100d * count) - deepest) / 1000d;

        var low = -deepest;
        var high = 0;
        while (high - low > 1)
        {
            var mid = low + (high - low) / 2;
            long total = 0;
            foreach (var bed in beds)
                total += Math.Max(0, bed + mid);

            if (total * 100 <= volume.Value)
                low = mid;
            else
                high = mid;
        }

        var wet = 0;
        var left = (long) volume.Value;
        foreach (var bed in beds)
        {
            if (bed + low < 0)
                continue;
            wet++;
            left -= (bed + low) * 100L;
        }
        return Math.Min(0f, low + left / (100d * wet)) / 1000d;
    }
}

/// <summary>Server-side transfer request for a finite surface instead of tapping an infinite tile.</summary>
[ByRefEvent]
public record struct WGBasinTransferEvent(Entity<RefillableSolutionComponent> Vessel, EntityUid User, TileRef Tile)
{
    public bool Handled;
}

using System.Linq;
using Content.Client.Clickable;
using Content.Shared._WG.BodyRig;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.Utility;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._WG.BodyRig;

// Shipped sprites as pixels. A packaged client has its RSIs packed into single files, so there is no PNG of a state to
// read: the RSI is loaded and its pixels copied out as it loads.
public sealed partial class BodyRigSystem
{
    /// <summary>
    /// The first frame of a state, straight-alpha RGBA for each facing; one facing for a state without any. All its frames,
    /// for each facing, and how long each shows in seconds are there too.
    /// </summary>
    private sealed record StateArt(Vector2i Size, byte[][] Facings, byte[][][] Frames, float[] Delays)
    {
        public byte[] Facing(int facing)
        {
            return Facings[facing < Facings.Length ? facing : 0];
        }
    }

    /// <summary>The states of an RSI that it has, of those asked for; all of them when none are named.</summary>
    private Dictionary<string, StateArt> ReadStates(ResPath path, IReadOnlyCollection<string>? states)
    {
        var read = new Dictionary<string, StateArt>();

        void Loaded(RsiLoadedEventArgs args)
        {
            if (args.Path != path || args.Atlas is not Image<Rgba32> atlas)
                return;

            var pixels = BodyRigPixels.Read(atlas);
            var rsi = args.Resource.RSI;
            var wanted = states ?? rsi.Select(state => state.StateId.Name ?? "").ToList();
            foreach (var name in wanted)
            {
                if (!rsi.TryGetState(name, out var state) || !args.AtlasOffsets.TryGetValue(name, out var offsets))
                    continue;

                var facings = new byte[state.RsiDirections == RsiDirectionType.Dir1 ? 1 : BodyRigRules.Facings][];
                var frames = new byte[facings.Length][][];
                for (var f = 0; f < facings.Length; f++)
                {
                    frames[f] = new byte[offsets[f].Length][];
                    for (var i = 0; i < frames[f].Length; i++)
                    {
                        frames[f][i] = Copy(offsets[f][i]);
                    }

                    facings[f] = frames[f][0];
                }

                read[name] = new StateArt(rsi.Size, facings, frames, state.GetDelays());
            }

            byte[] Copy(Vector2i corner)
            {
                var copy = new byte[rsi.Size.X * rsi.Size.Y * 4];
                for (var y = 0; y < rsi.Size.Y; y++)
                {
                    Array.Copy(pixels, ((corner.Y + y) * atlas.Width + corner.X) * 4, copy, y * rsi.Size.X * 4, rsi.Size.X * 4);
                }

                return copy;
            }
        }

        _resCache.OnRsiLoaded += Loaded;
        try
        {
            // Loaded outside the cache, so it is dropped again once read.
            var resource = new RSIResource();
            resource.Load(IoCManager.Instance!, path);
            if (_clickMaps is ClickMapManager clickMaps)
                clickMaps.Forget(resource.RSI);
        }
        catch (Exception e)
        {
            Log.Error($"Custom bodies couldn't read {path}: {e.Message}");
        }
        finally
        {
            _resCache.OnRsiLoaded -= Loaded;
        }

        return read;
    }

    /// <summary>A state's art as a part's sheet on a 32 canvas, or null for art of another size.</summary>
    private static byte[]? ToSheet(StateArt art)
    {
        const int size = BodyRigRules.FrameSize;
        if (art.Size != new Vector2i(size, size))
            return null;

        var sheet = new byte[BodyRigRules.SheetBytes(size)];
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            var pixels = art.Facing(f);
            for (var y = 0; y < size; y++)
            {
                Array.Copy(pixels, y * size * 4, sheet, BodyRigRules.PixelIndex(size, f, 0, y), size * 4);
            }
        }

        return BodyRigCodec.Tidy(sheet);
    }
}

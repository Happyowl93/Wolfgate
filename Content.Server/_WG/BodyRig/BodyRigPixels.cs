using Content.Shared._WG.BodyRig;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Server._WG.BodyRig;

/// <summary>Reads image pixels on the server, which isn't sandboxed.</summary>
public static class BodyRigPixels
{
    public static readonly BodyRigCodec.PixelReader Read = image =>
    {
        var pixels = new byte[image.Width * image.Height * 4];
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var pixel = image[x, y];
                var i = (y * image.Width + x) * 4;
                pixels[i] = pixel.R;
                pixels[i + 1] = pixel.G;
                pixels[i + 2] = pixel.B;
                pixels[i + 3] = pixel.A;
            }
        }

        return pixels;
    };
}

using Content.Client._WG.CustomMarkings;
using Content.Shared._WG.BodyRig;
using Robust.Client.Graphics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._WG.CharacterStudio;

/// <summary>Makes a small picture of a body or a part, in a character's colours and cut to what is drawn.</summary>
public static class StudioThumbnail
{
    /// <summary>Smallest side of the picture, so that a part of a few pixels isn't blown up beyond recognition.</summary>
    private const int MinSide = 16;

    public static OwnedTexture Make(IClyde clyde, BodyRigData body, Color skin, Color eyes)
    {
        var tinted = BodyRigRules.Tint(body, skin, eyes);
        var canvas = body.Canvas;
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            var sheet = new byte[BodyRigRules.SheetBytes(canvas)];
            BodyRigBaker.Composite(tinted, new List<int>(CustomMarkingSystem.RigOrder(tinted, f)), f, sheet);
            if (Bounds(sheet, canvas, f) is not { } bounds)
                continue;

            // A square around what is drawn, with a pixel to spare, as far as the canvas goes.
            var side = Math.Min(canvas, Math.Max(MinSide, Math.Max(bounds.Width, bounds.Height) + 2));
            var left = Math.Clamp(bounds.Left - (side - bounds.Width) / 2, 0, canvas - side);
            var top = Math.Clamp(bounds.Top - (side - bounds.Height) / 2, 0, canvas - side);
            using var image = new Image<Rgba32>(side, side);
            for (var y = 0; y < side; y++)
            {
                for (var x = 0; x < side; x++)
                {
                    var at = BodyRigRules.PixelIndex(canvas, f, left + x, top + y);
                    image[x, y] = new Rgba32(sheet[at], sheet[at + 1], sheet[at + 2], sheet[at + 3]);
                }
            }

            return clyde.LoadTextureFromImage(image, "wg-character-studio-thumbnail");
        }

        using var blank = new Image<Rgba32>(MinSide, MinSide);
        return clyde.LoadTextureFromImage(blank, "wg-character-studio-thumbnail");
    }

    /// <summary>A picture of a body, or of one part of it, from all four sides next to each other.</summary>
    public static OwnedTexture MakeFacings(IClyde clyde, BodyRigData body, int? part, Color skin, Color eyes)
    {
        var tinted = BodyRigRules.Tint(body, skin, eyes);
        var canvas = body.Canvas;
        var sheet = new byte[BodyRigRules.SheetBytes(canvas)];
        var side = MinSide;
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            var order = part is { } only ? new List<int> { only } : new List<int>(CustomMarkingSystem.RigOrder(tinted, f));
            BodyRigBaker.Composite(tinted, order, f, sheet);
            if (Bounds(sheet, canvas, f) is { } bounds)
                side = Math.Min(canvas, Math.Max(side, Math.Max(bounds.Width, bounds.Height)));
        }

        // Every side at the same scale, with a pixel between them.
        using var image = new Image<Rgba32>((side + 1) * BodyRigRules.Facings - 1, side);
        for (var f = 0; f < BodyRigRules.Facings; f++)
        {
            if (Bounds(sheet, canvas, f) is not { } bounds)
                continue;

            var left = Math.Clamp(bounds.Left - (side - bounds.Width) / 2, 0, canvas - side);
            var top = Math.Clamp(bounds.Top - (side - bounds.Height) / 2, 0, canvas - side);
            for (var y = 0; y < side; y++)
            {
                for (var x = 0; x < side; x++)
                {
                    var at = BodyRigRules.PixelIndex(canvas, f, left + x, top + y);
                    image[f * (side + 1) + x, y] = new Rgba32(sheet[at], sheet[at + 1], sheet[at + 2], sheet[at + 3]);
                }
            }
        }

        return clyde.LoadTextureFromImage(image, "wg-character-studio-thumbnail");
    }

    private static UIBox2i? Bounds(byte[] sheet, int canvas, int facing)
    {
        int left = canvas, top = canvas, right = 0, bottom = 0;
        for (var y = 0; y < canvas; y++)
        {
            for (var x = 0; x < canvas; x++)
            {
                if (sheet[BodyRigRules.PixelIndex(canvas, facing, x, y) + 3] == 0)
                    continue;

                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x + 1);
                bottom = Math.Max(bottom, y + 1);
            }
        }

        return right == 0 ? null : new UIBox2i(left, top, right, bottom);
    }
}

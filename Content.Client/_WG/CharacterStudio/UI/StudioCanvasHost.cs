using System.Numerics;
using Content.Client._WG.CustomMarkings.UI;
using Robust.Client.UserInterface;

namespace Content.Client._WG.CharacterStudio.UI;

/// <summary>Shows the canvas in its middle at the largest whole zoom that fits, so every art pixel is the same size.</summary>
public sealed class StudioCanvasHost : Control
{
    private const float MinSide = 256;

    private readonly CustomMarkingCanvas _canvas;

    public StudioCanvasHost(CustomMarkingCanvas canvas)
    {
        _canvas = canvas;
        _canvas.MinSize = Vector2.Zero;
        HorizontalExpand = true;
        VerticalExpand = true;
        AddChild(canvas);
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        _canvas.Measure(availableSize);
        return new Vector2(MinSide, MinSide);
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        // The canvas is centred in what it is given, so it is told its size rather than given just that much.
        var zoom = MathF.Max(1, MathF.Floor(MathF.Min(finalSize.X, finalSize.Y) * UIScale / _canvas.Size));
        var side = zoom * _canvas.Size / UIScale;
        var size = new Vector2(side, side);
        if (_canvas.SetSize != size)
            _canvas.SetSize = size;

        _canvas.Measure(size);
        _canvas.Arrange(UIBox2.FromDimensions(Vector2.Zero, finalSize));
        return finalSize;
    }
}

using System.Numerics;
using Content.Shared._WG.BodyRig;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;

namespace Content.Client._WG.CharacterStudio.UI;

/// <summary>A doll as the game draws it, at the largest whole zoom its body's canvas fits in.</summary>
public sealed class StudioDollView : Control
{
    private const float Side = 128;

    private readonly IEntityManager _entMan;
    private readonly SpriteSystem _sprites;
    private readonly Direction _direction;

    public EntityUid? Doll;

    public int Canvas = BodyRigRules.FrameSize;

    /// <summary>The human frame's corner on the canvas. Its middle is where the doll stands.</summary>
    public Vector2i Frame;

    public StudioDollView(IEntityManager entMan, Direction direction)
    {
        _entMan = entMan;
        _sprites = entMan.System<SpriteSystem>();
        _direction = direction;
        MinSize = new Vector2(Side, Side);
        // The button it sits in takes the clicks.
        MouseFilter = MouseFilterMode.Ignore;
        RectClipContent = true;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        if (Doll is not { } doll || !_entMan.EntityExists(doll))
            return;

        var zoom = MathF.Max(1, MathF.Floor(MathF.Min(PixelSize.X, PixelSize.Y) / (float) Canvas));
        var half = BodyRigRules.FrameSize / 2f;
        var fromMiddle = new Vector2(Frame.X + half, Frame.Y + half) - new Vector2(Canvas, Canvas) / 2;
        var at = (Vector2) PixelSize / 2 + fromMiddle * zoom;

        // Nothing else draws a doll, so its layers would otherwise wait to be updated.
        _sprites.ForceUpdate(doll);
        handle.DrawEntity(doll, at, new Vector2(zoom, zoom), Angle.Zero, Angle.Zero, _direction);
    }
}

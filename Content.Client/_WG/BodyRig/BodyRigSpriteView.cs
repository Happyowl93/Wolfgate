using System.Numerics;
using Content.Client._WG.Liquids;
using Content.Shared._WG.Liquids;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Client.Utility;
using Robust.Shared.Graphics.RSI;

namespace Content.Client._WG.BodyRig;

/// <summary>
/// A sprite view that may show somebody who is elsewhere, turned some other way. What a custom body has at anchors is
/// placed for the facing its wearer has there, so it is placed for the one shown while this draws.
/// </summary>
[Virtual]
public class BodyRigSpriteView : SpriteView
{
    public BodyRigSpriteView()
    {
    }

    public BodyRigSpriteView(NetEntity uid, IEntityManager entMan) : base(uid, entMan)
    {
    }

    private Vector2 _iconSize;

    protected override Vector2 MeasureOverride(Vector2 availableSize) =>
        _iconSize = base.MeasureOverride(availableSize);

    protected override void Draw(IRenderHandle renderHandle)
    {
        if (Entity is { } item && EntMan.HasComponent<WGCoatingComponent>(item.Owner) &&
            EntMan.System<WGCoatingVisualsSystem>().InventoryPass(item.Owner) is { } passes)
        {
            EntMan.System<SpriteSystem>().ForceUpdate(item.Owner);
            var fit = Size / Vector2.Max(Vector2.One, _iconSize);
            var stretch = Stretch switch
            {
                StretchMode.Fit => MathF.Min(1f, MathF.Min(fit.X, fit.Y)),
                StretchMode.Fill => MathF.Min(fit.X, fit.Y),
                _ => 1f,
            };
            var scale = Scale * (UIScale * stretch);
            var offset = SpriteOffset ? Vector2.Zero :
                (-EyeRotation).RotateVec(item.Comp1.Offset * scale) * new Vector2(1f, -1f) * EyeManager.PixelsPerMeter;
            var world = renderHandle.DrawingHandleWorld;
            var previous = world.Modulate;
            world.Modulate *= Modulate * ActualModulateSelf;
            try
            {
                renderHandle.DrawEntity(item.Owner, PixelSize / 2 - offset, scale, WorldRotation, EyeRotation,
                    OverrideDirection, item.Comp1, item.Comp2, postShaders: passes);
            }
            finally
            {
                world.Modulate = previous;
            }
            return;
        }

        if (Entity is not { } entity || !EntMan.TrySystem(out BodyRigSystem? bodies) || !bodies.IsWorn(entity))
        {
            base.Draw(renderHandle);
            return;
        }

        var facing = bodies.Turn(entity, FacingOf(entity.Comp2));
        try
        {
            base.Draw(renderHandle);
        }
        finally
        {
            bodies.Turn(entity, facing);
        }
    }

    private RsiDirection FacingOf(TransformComponent xform)
    {
        if (OverrideDirection is { } direction)
            return direction.Convert(RsiDirectionType.Dir4);

        var angle = (WorldRotation ?? EntMan.System<SharedTransformSystem>().GetWorldRotation(xform)) + EyeRotation;
        return SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, angle.Reduced().FlipPositive());
    }
}

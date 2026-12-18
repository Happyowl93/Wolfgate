using System.Numerics;
using Content.Shared._CE.ZLevels.Core.EntitySystems;
using Content.Shared._WG.Liquids;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map.Components;

namespace Content.Client._Mono.Water;

public sealed partial class WaterOverlay
{
    private readonly HashSet<EntityUid> _wgBelow = new();
    private readonly List<(Entity<SpriteComponent> Sprite, TransformComponent Xf, float Depth)> _wgVisible = new();

    /// <summary>Draw live sprites in the surface grid pass so decks and characters naturally cover them.</summary>
    public void WgDrawSeabedEntities(DrawingHandleWorld handle, Box2 bounds, Angle eye)
    {
        if (!_entManager.HasComponent<MapComponent>(Grid.Owner) ||
            !_entManager.System<CESharedZLevelsSystem>().TryMapDown(Grid.Owner, out var bed) ||
            !_entManager.HasComponent<WGSwimBelowComponent>(bed.Owner))
            return;

        _wgBelow.Clear();
        _lookup.GetEntitiesIntersecting(bed.Owner, bounds, _wgBelow, LookupFlags.Uncontained | LookupFlags.Approximate);
        foreach (var uid in _wgBelow)
        {
            if (!_entManager.TryGetComponent<SpriteComponent>(uid, out var sprite) || !sprite.AddToTree ||
                !_entManager.TryGetComponent<TransformComponent>(uid, out var xf) || xf.ParentUid != bed.Owner ||
                !bounds.Contains(xf.LocalPosition))
                continue;

            var depth = _wgWater.SeabedViewDepth(Grid, xf.LocalPosition.Floored());
            if (depth > 0f)
                _wgVisible.Add(((uid, sprite), xf, depth));
        }
        if (_wgVisible.Count == 0)
            return;

        _wgVisible.Sort(static (a, b) =>
        {
            var order = a.Sprite.Comp.DrawDepth.CompareTo(b.Sprite.Comp.DrawDepth);
            return order != 0 ? order : b.Xf.LocalPosition.Y.CompareTo(a.Xf.LocalPosition.Y);
        });
        var sprites = _entManager.System<SpriteSystem>();
        var old = handle.Modulate;
        foreach (var (sprite, xf, depth) in _wgVisible)
        {
            var clarity = Math.Clamp(1f - depth * 0.075f, 0.38f, 0.92f);
            var position = xf.LocalPosition;
            var tint = new Color(0.52f + 0.38f * clarity, 0.9f, 1f, clarity);
            if (_entManager.TryGetComponent<PointLightComponent>(sprite.Owner, out var light) && light.AddToTree)
            {
                // RenderSprite leaves its last layer transform on the drawing handle.
                handle.SetTransform(Matrix3x2.Identity);
                var radius = Math.Clamp(light.Radius * 0.18f, 0.18f, 1.15f);
                var glow = light.Color;
                for (var i = 1; i <= 6; i++)
                    handle.DrawCircle(position, radius * i / 6f, glow.WithAlpha(0.08f * clarity));
                tint = Color.White.WithAlpha(0.66f + clarity * 0.32f);
            }

            handle.Modulate = old * tint;
            sprites.RenderSprite(sprite, handle, eye, xf.LocalRotation, position);
            handle.Modulate = old;
        }
        _wgVisible.Clear();
    }
}

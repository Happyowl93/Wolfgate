using System.Numerics;
using Content.Shared._WG.Wolfmed.Consciousness;
using Robust.Client.Graphics;

namespace Content.Client.Overlays;

public sealed partial class EntityHealthBarOverlay
{
    /// <summary>Show remaining function while upright, and a distinct symbol even at zero reserve.</summary>
    private bool DrawWolfmed(EntityUid uid, DrawingHandleWorld handle, Box2 bounds, Vector2 position, Matrix3x2 rotation)
    {
        if (!_entManager.TryGetComponent<WolfmedConsciousnessComponent>(uid, out var vitals))
            return false;

        if (!_entManager.System<SharedWolfmedConsciousnessSystem>().OwnsMobState(uid))
            return false;

        var state = vitals.Reading.Condition;
        var reserve = vitals.Reading.Reserve;
        if (state == WolfmedCondition.Dead || reserve == 100)
            return true;

        var (color, symbol) = state switch
        {
            WolfmedCondition.Downed => (Color.Orange, "0010000100101010111000100"),
            WolfmedCondition.KnockedOut => (Color.LightBlue, "1111100010001000100011111"),
            WolfmedCondition.Incapacitated => (Color.Salmon, "0010000100111110010000100"),
            WolfmedCondition.Dying => (Color.Violet, "0000000000111110000000000"),
            WolfmedCondition.Rebooting => (Color.Cyan, "0111110000101011000101110"),
            WolfmedCondition.Offline => (Color.IndianRed, "1000101010001000101010001"),
            WolfmedCondition.Severe => (Color.Orange, "0010000100001000000000100"),
            WolfmedCondition.Wounded => (Color.Gold, ""),
            _ => (Color.LightGreen, ""),
        };

        handle.SetTransform(rotation * Matrix3x2.CreateTranslation(position));
        var origin = new Vector2(0, bounds.Height / 2);
        void Rect(float x, float y, float width, float height, Color tint)
        {
            var corner = origin + new Vector2(x, y) / EyeManager.PixelsPerMeter;
            handle.DrawRect(new Box2(corner, corner + new Vector2(width, height) / EyeManager.PixelsPerMeter), tint);
        }

        Rect(-9, -3, 18, 4, Color.Black.WithAlpha(0.8f));
        Rect(-8, -2, 16, 2, color.WithAlpha(0.22f));
        if (reserve > 0)
            Rect(-8, -2, 16f * reserve / 100, 2, color);

        if (symbol.Length > 0)
        {
            Rect(-3.5f, 0, 7, 7, Color.Black.WithAlpha(0.8f));
            for (var i = 0; i < symbol.Length; i++)
            {
                if (symbol[i] == '1')
                    Rect(i % 5 - 2.5f, 5 - i / 5, 1, 1, color);
            }
        }

        return true;
    }
}

using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._WG.Liquids;

/// <summary>Short-lived expanding ripples. All positions are local to the client.</summary>
public sealed partial class WGWakeOverlay : Overlay
{
    [Dependency] private IGameTiming _time = default!;

    [Dependency] private IPrototypeManager _prototypes = default!;
    private readonly ShaderInstance _glow;
    private readonly record struct Ripple(MapId Map, Vector2 Position, float Size, float Glow, TimeSpan Born);
    private readonly Queue<Ripple> _rings = new();
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    public WGWakeOverlay()
    {
        IoCManager.InjectDependencies(this);
        _glow = _prototypes.Index(SpriteSystem.UnshadedId).Instance();
        ZIndex = 13;
    }

    /// <summary>Keep memory bounded even in a crowd.</summary>
    public void Add(MapId map, Vector2 position, float size, float glow)
    {
        if (_rings.Count >= 128)
            _rings.Dequeue();
        _rings.Enqueue(new Ripple(map, position, size, glow, _time.RealTime));
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var now = _time.RealTime;
        while (_rings.TryPeek(out var first) && (now - first.Born).TotalSeconds >= 0.9)
            _rings.Dequeue();

        foreach (var ring in _rings)
        {
            if (ring.Map != args.MapId || !args.WorldAABB.Contains(ring.Position))
                continue;
            var age = (float) (now - ring.Born).TotalSeconds / 0.9f;
            var radius = ring.Size * (0.25f + 0.75f * age);
            var tint = Color.InterpolateBetween(new Color(0.78f, 0.96f, 1f, 0.6f),
                new Color(0.12f, 1f, 0.92f, 1f), ring.Glow);
            tint = tint.WithAlpha(tint.A * (1f - age));
            if (ring.Glow > 0f)
                args.WorldHandle.UseShader(_glow);
            var phase = ring.Position.X * 5f + ring.Position.Y * 7f;
            for (var i = 0; i < 9; i++)
            {
                var angle = phase + i * 2.4f;
                var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var point = ring.Position + dir * (radius * (0.78f + i % 3 * 0.11f));
                var size = (0.026f + 0.013f * (i % 3)) * (1f - 0.55f * age);
                if (ring.Glow > 0f)
                    args.WorldHandle.DrawCircle(point, size * 2.8f,
                        new Color(0f, 0.68f, 1f, 0.28f * ring.Glow * (1f - age)));
                args.WorldHandle.DrawRect(Box2.CenteredAround(point, new Vector2(size * 2f)), tint);
            }
            if (ring.Glow > 0f)
                args.WorldHandle.UseShader(null);
        }
    }
}

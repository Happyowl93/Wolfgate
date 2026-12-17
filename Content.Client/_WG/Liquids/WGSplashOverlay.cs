using System.Numerics;
using Content.Shared._WG.Liquids;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._WG.Liquids;

/// <summary>Grid-relative arcs over the crew and fading specks below them. No droplet entities.</summary>
public sealed partial class WGSplashOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IGameTiming _time = default!;
    private readonly SharedTransformSystem _transform;
    private readonly Queue<(EntityUid Grid, WGSplashEvent Spray, TimeSpan Born)> _bursts = new();

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV | OverlaySpace.WorldSpaceBelowEntities;

    public WGSplashOverlay()
    {
        IoCManager.InjectDependencies(this);
        _transform = _entities.System<SharedTransformSystem>();
    }

    /// <summary>Keep a fixed upper bound on busy scenes.</summary>
    public void Add(EntityUid grid, WGSplashEvent spray)
    {
        if (_bursts.Count >= 64)
            _bursts.Dequeue();
        _bursts.Enqueue((grid, spray, _time.RealTime));
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var now = _time.RealTime;
        var floor = args.Space == OverlaySpace.WorldSpaceBelowEntities;
        while (_bursts.TryPeek(out var first) && (now - first.Born).TotalSeconds > 12)
            _bursts.Dequeue();

        foreach (var (grid, spray, born) in _bursts)
        {
            var age = (float) (now - born).TotalSeconds;
            if (age > (floor && spray.Mist ? 12f : 0.6f) ||
                !_entities.TryGetComponent<TransformComponent>(grid, out var xform) || xform.MapID != args.MapId)
                continue;
            var matrix = _transform.GetWorldMatrix(grid);
            var origin = Vector2.Transform(spray.Origin, matrix);
            if (!args.WorldAABB.Enlarged(7f).Contains(origin))
                continue;
            var count = spray.Ends.Length == 1 ? 18 : 6;
            for (var ray = 0; ray < spray.Ends.Length; ray++)
            {
                var delta = Vector2.Transform(spray.Ends[ray], matrix) - origin;
                for (var i = 0; i < count; i++)
                {
                    var n = ray * count + i;
                    var progress = age / (0.32f + 0.04f * (n % 5));
                    if (floor != (progress >= 1f))
                        continue;
                    var t = Math.Min(1f, progress);
                    var lateral = new Vector2(MathF.Sin(n * 4.1f), MathF.Cos(n * 2.4f)) * (0.05f + 0.025f * (n % 4));
                    var point = origin + (delta * (0.4f + 0.6f * (i + 1) / count) + lateral) * t;
                    point.Y += (1f - t) * (0.22f + t * (spray.Mist ? 0.5f : 1.5f));
                    var size = (n % 3 == 0 ? 2f : 1f) / 32f;
                    var alpha = floor ? 0.5f * (1f - age / (spray.Mist ? 12f : 0.6f)) : 0.9f;
                    var color = Color.InterpolateBetween(spray.Tint, Color.White, n % 4 == 0 ? 0.42f : 0.04f);
                    args.WorldHandle.DrawRect(Box2.CenteredAround(point, new Vector2(size)), color.WithAlpha(alpha));
                }
            }
        }
    }
}

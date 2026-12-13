using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;

namespace Content.Client._WG.Numob;

/// <summary>Draws each numob's debug text above it, stacking labels so they don't overlap.</summary>
public sealed class NumobDebugOverlay : Overlay
{
    private const float Padding = 4f;
    private const float Gap = 2f;
    private const float HeadOffset = 0.75f;
    private const int MaxTries = 256;
    private const float ReferenceHeight = 1080f;

    private static readonly Color Fill = Color.FromHex("#101014E6");
    private static readonly Color Outline = Color.FromHex("#C8C8C8");

    private readonly NumobDebugSystem _system;
    private readonly SharedTransformSystem _transform;
    private readonly EntityQuery<TransformComponent> _xformQuery;
    private readonly Font _font;

    private readonly List<Label> _labels = new();
    private readonly List<UIBox2> _placed = new();
    private readonly Dictionary<EntityUid, (string Text, float Scale, Vector2 Size)> _sizes = new();

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public NumobDebugOverlay(IEntityManager entManager, IResourceCache cache, NumobDebugSystem system)
    {
        _system = system;
        _transform = entManager.System<SharedTransformSystem>();
        _xformQuery = entManager.GetEntityQuery<TransformComponent>();
        _font = new VectorFont(cache.GetResource<FontResource>("/Fonts/RobotoMono/RobotoMono-Regular.ttf"), 12);
    }

    /// <summary>Measures, places and draws a label for every mob in view.</summary>
    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.ViewportControl == null)
            return;

        var handle = args.ScreenHandle;
        var bounds = args.ViewportBounds;
        var scale = MathF.Max((args.ViewportControl as Control)?.UIScale ?? 1f, bounds.Height / ReferenceHeight);
        scale = MathF.Round(scale * 4f) / 4f;
        var padding = MathF.Round(Padding * scale);
        var gap = MathF.Round(Gap * scale);

        _labels.Clear();
        _placed.Clear();

        foreach (var (uid, text) in _system.Text)
        {
            if (!_xformQuery.TryGetComponent(uid, out var xform) || xform.MapID != args.MapId)
                continue;

            var world = _transform.GetWorldPosition(xform);
            if (!args.WorldAABB.Contains(world))
                continue;

            var mob = args.ViewportControl.WorldToScreen(world);
            var lift = (args.ViewportControl.WorldToScreen(world + new Vector2(HeadOffset, 0f)) - mob).Length();
            if (!_sizes.TryGetValue(uid, out var cached)
                || !ReferenceEquals(cached.Text, text)
                || cached.Scale != scale)
            {
                var measured = handle.GetDimensions(_font, text, scale) + new Vector2(padding * 2f);
                cached = (text, scale, new Vector2(MathF.Ceiling(measured.X), MathF.Ceiling(measured.Y)));
                _sizes[uid] = cached;
            }

            var size = cached.Size;
            _labels.Add(new Label(uid, text, mob, lift, size));
        }

        if (_sizes.Count > _system.Text.Count * 2)
            _sizes.Clear();

        _labels.Sort(static (a, b) =>
        {
            var order = b.Mob.Y.CompareTo(a.Mob.Y);
            return order != 0 ? order : a.Uid.CompareTo(b.Uid);
        });

        foreach (var label in _labels)
        {
            var size = label.Size;
            var startLeft = MathF.Floor(Math.Clamp(label.Mob.X - size.X / 2f, bounds.Left,
                Math.Max(bounds.Left, bounds.Right - size.X)));
            var startTop = MathF.Floor(Math.Clamp(label.Mob.Y - label.Lift - size.Y, bounds.Top,
                Math.Max(bounds.Top, bounds.Bottom - size.Y)));
            var left = startLeft;
            var top = startTop;

            for (var i = 0; i < MaxTries; i++)
            {
                var hit = false;

                foreach (var other in _placed)
                {
                    if (left >= other.Right + gap || left + size.X + gap <= other.Left ||
                        top >= other.Bottom + gap || top + size.Y + gap <= other.Top)
                        continue;

                    top = other.Top - gap - size.Y;
                    hit = true;
                    break;
                }

                if (!hit)
                    break;

                if (top < bounds.Top)
                {
                    top = startTop;
                    left += size.X + gap;
                }
            }

            var box = UIBox2.FromDimensions(new Vector2(left, top), size);
            _placed.Add(box);

            if (left != startLeft || top != startTop)
                handle.DrawLine(new Vector2(box.Center.X, box.Bottom), label.Mob, Outline);
        }

        for (var i = 0; i < _labels.Count; i++)
        {
            var box = _placed[i];
            handle.DrawRect(box, Fill);
            handle.DrawRect(box, Outline, false);
            handle.DrawString(_font, box.TopLeft + new Vector2(padding), _labels[i].Text, scale, Color.White);
        }
    }

    /// <summary>One mob's label before placement: its screen position, head lift and box size.</summary>
    private readonly record struct Label(EntityUid Uid, string Text, Vector2 Mob, float Lift, Vector2 Size);
}

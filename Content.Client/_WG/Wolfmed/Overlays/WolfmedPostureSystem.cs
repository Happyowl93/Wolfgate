using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared.Buckle;
using Content.Shared.Standing;
using Robust.Client.GameObjects;

namespace Content.Client._WG.Wolfmed.Overlays;

/// <summary>Small posture changes and chassis power pulses visible without medical equipment.</summary>
public sealed partial class WolfmedPostureSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!;

    private readonly Dictionary<EntityUid, (Angle Base, Angle Pose, Color Original, Color Tint)> _last = new();
    private float _time;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(AnimationPlayerSystem));
        UpdatesAfter.Add(typeof(AppearanceSystem));
    }

    public override void FrameUpdate(float frameTime)
    {
        // Preserve changes made by standing, damage flashes and other animations.
        foreach (var (uid, previous) in _last)
        {
            if (!TryComp(uid, out SpriteComponent? sprite))
                continue;
            if (sprite.Rotation == previous.Pose && previous.Pose != previous.Base)
                _sprites.SetRotation((uid, sprite), previous.Base);
            if (sprite.Color == previous.Tint && previous.Original != previous.Tint)
                _sprites.SetColor((uid, sprite), previous.Original);
        }
        _last.Clear();
        _time = (_time + frameTime) % 60f;

        var query = EntityQueryEnumerator<WolfmedConsciousnessComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var vitals, out var sprite))
        {
            var state = vitals.Reading.Condition;
            var offline = state == WolfmedCondition.Offline ||
                          state == WolfmedCondition.Dying && vitals.Reading.Mechanical;
            if (!offline && state is not (WolfmedCondition.Downed or WolfmedCondition.KnockedOut or
                WolfmedCondition.Rebooting) ||
                HasComp<WolfmedPlayingDeadComponent>(uid) || !sprite.Visible ||
                !_standing.IsDown(uid) || _buckle.IsBuckled(uid))
                continue;

            var wave = MathF.Sin(_time * MathF.Tau);
            var tilt = state switch
            {
                WolfmedCondition.Downed => 12f + 2f * wave,
                WolfmedCondition.KnockedOut => 4f * MathF.Max(0, wave),
                _ => 0f,
            };
            var tint = state switch
            {
                WolfmedCondition.Rebooting => new Color(0.65f + wave * 0.3f, 0.9f, 1f),
                _ when offline => new Color(0.62f, 0.62f, 0.66f),
                _ => Color.White,
            };
            var rotation = sprite.Rotation + Angle.FromDegrees(tilt);
            var color = sprite.Color * tint;
            _last[uid] = (sprite.Rotation, rotation, sprite.Color, color);
            if (rotation != sprite.Rotation)
                _sprites.SetRotation((uid, sprite), rotation);
            if (color != sprite.Color)
                _sprites.SetColor((uid, sprite), color);
        }
    }
}

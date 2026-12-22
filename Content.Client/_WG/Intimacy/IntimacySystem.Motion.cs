using System.Numerics;
using Content.Shared._WG.Intimacy;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Timing;

namespace Content.Client._WG.Intimacy;

public sealed partial class IntimacySystem
{
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;

    private IntimacyView? _motion;
    private readonly Lean _self = new();
    private readonly Lean _partner = new();
    private readonly Lean _furniture = new();

    private sealed class Lean
    {
        public EntityUid? Body;
        public Vector2 Baseline;
        public Vector2 Applied;
        public float Strength;
        public Vector2 Smoothed;
        public readonly Dictionary<SpriteComponent.Layer, Part> Parts = new();
    }

    /// <summary>Both clients sample the same server clock. No transform or physics changes are predicted.</summary>
    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (_motion is not { } view)
            return;

        var a = GetEntity(view.Self);
        var b = GetEntity(view.PartnerBody);
        var elapsed = (float) (_timing.CurTime - view.Started).TotalSeconds;
        if (!IsOpen || view.Phase == IntimacyPhase.Active && elapsed >= 60 || !Exists(a) || !Exists(b))
        {
            StopMotion();
            return;
        }

        var delta = _transform.GetWorldPosition(b) - _transform.GetWorldPosition(a);
        if (view.PartnerInitiated)
            delta = -delta;
        var distance = delta.Length();
        var axis = distance > 0.01f ? delta / distance : Vector2.Zero;
        var attached = view.Phase == IntimacyPhase.Attached;
        var phase = MathF.Tau * elapsed * 1000 / (attached ? 2500 : view.IntervalMs);
        phase += 0.1f * MathF.Sin(phase * 0.5f) * MathF.Sin(phase);
        var wave = 0.5f - 0.5f * MathF.Cos(phase);
        var amount = view.Intensity switch
        {
            InteractionIntensity.Gentle => 0.04f,
            InteractionIntensity.Strong => 0.09f,
            _ => 0.065f,
        };
        var action = _proto.Index<IntimacyActionPrototype>(view.Action!);
        var style = attached ? InteractionStyle.Hold : action.Style;
        if (view.Paused)
            amount = 0;
        var side = new Vector2(axis.Y, -axis.X);
        if (distance < 0.01f)
            side = Vector2.UnitX;
        var reach = Math.Min(amount, distance * 0.2f);
        var swing = MathF.Sin(phase);
        var lift = Vector2.UnitY * amount;
        var offset = axis * reach * (0.25f + wave * 0.75f);
        var movement = style switch
        {
            InteractionStyle.Hold => offset * 0.6f + lift * (wave * 0.14f),
            InteractionStyle.Kiss => offset * (1.4f - wave) + lift * ((1 - wave) * 0.4f),
            InteractionStyle.Massage => offset + side * (amount * swing * 0.35f),
            InteractionStyle.Glide => side * (amount * swing) + offset * 0.5f,
            InteractionStyle.Tap => offset + lift * (MathF.Abs(swing) * 0.36f),
            InteractionStyle.Pulse => offset + lift * (wave * wave * 0.8f),
            InteractionStyle.Buzz => offset * 0.5f + side * (amount * MathF.Sin(phase * 5) * 0.2f),
            InteractionStyle.Chime => side * (swing * amount) + lift * (MathF.Abs(swing) * 0.8f),
            InteractionStyle.Rock => offset + lift * (wave * 0.9f),
            _ => offset + lift * (swing * 0.45f),
        };
        var lag = phase - 0.55f;
        var recoil = 0.5f - 0.5f * MathF.Cos(lag);
        var response = -axis * reach * (0.25f + recoil * 0.5f)
            + lift * (MathF.Sin(lag) * (style == InteractionStyle.Rock ? 0.62f : 0.23f))
            + side * (amount * MathF.Sin(lag) * (style == InteractionStyle.Glide ? 0.7f : 0.14f));
        var stance = attached ? PairPose.Free : view.Stance;
        var close = axis * Math.Min(distance * 0.31f, 0.24f);
        var anchor = stance switch
        {
            PairPose.Facing => close * 0.6f,
            PairPose.Embrace => close,
            PairPose.Behind => close + Vector2.UnitY * 0.07f,
            PairPose.Alongside => close * 0.4f + side * 0.055f,
            PairPose.Lap => close * 1.6f + Vector2.UnitY * 0.08f,
            PairPose.Kneeling => close * 0.6f - Vector2.UnitY * 0.11f,
            PairPose.Reclining => close * 0.5f,
            PairPose.Spooning => close + Vector2.UnitY * 0.04f,
            PairPose.Leaning => -close * 0.22f,
            PairPose.AllFours => close * 0.35f - Vector2.UnitY * 0.045f,
            _ => Vector2.Zero,
        };
        var hold = attached || view.Embrace;
        if (hold)
            anchor += close * 0.32f;
        void Animate(Lean lean, EntityUid uid, InteractionPosture? posture, bool follow, MotionState state)
        {
            var strength = state.Level switch { MotionLevel.Subtle => 0.62f, MotionLevel.Pronounced => 1.3f, _ => 1f };
            strength *= state.Stage switch
            {
                ReactionStage.Starting => 0.75f,
                ReactionStage.Building => 1.12f,
                ReactionStage.Peak => 1.24f,
                ReactionStage.Recovery => 0.55f,
                _ => 1f,
            };
            var position = follow ? -anchor * (stance == PairPose.Lap ? 0.15f : 0.46f) : anchor;
            Apply(lean, uid, posture, position + (follow ? response : movement) * strength, frameTime);
            AnimateLayers(lean, uid, state, style, follow ? lag : phase, elapsed, strength,
                follow ? PairPose.Free : stance, hold, view.Paused, frameTime);
        }
        Animate(_self, a, view.Posture, view.PartnerInitiated, view.Motion);
        if (!view.Solo)
            Animate(_partner, b, view.PartnerPosture, !view.PartnerInitiated, view.PartnerMotion);
        if (TryGetEntity(view.Furniture, out var furniture))
            Apply(_furniture, furniture.Value, null, -lift * (recoil * 0.34f) + side * (swing * amount * 0.09f), frameTime);
        else
            Restore(_furniture);
    }

    /// <summary>Ease posture changes and preserve offsets written by other effects.</summary>
    private void Apply(Lean lean, EntityUid uid, InteractionPosture? posture, Vector2 world, float frameTime)
    {
        if (lean.Body != uid)
            Restore(lean);
        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        var strength = posture switch
        {
            InteractionPosture.Seated => 0.55f,
            InteractionPosture.Lying or InteractionPosture.Reclining => 0.3f,
            _ => 1f,
        };
        lean.Strength += (strength - lean.Strength) * (1f - MathF.Exp(-12f * frameTime));
        if (lean.Body == null || sprite.Offset != lean.Applied)
            lean.Baseline = sprite.Offset;

        lean.Smoothed = Vector2.Lerp(lean.Smoothed, world, 1f - MathF.Exp(-20f * frameTime));
        var rotation = _transform.GetWorldRotation(uid);
        if (sprite.SnapCardinals)
            rotation -= rotation.GetCardinalDir().ToAngle();
        var local = (sprite.NoRotation ? _eye.CurrentEye.Rotation : -rotation).RotateVec(lean.Smoothed);
        lean.Body = uid;
        lean.Applied = lean.Baseline + local * lean.Strength;
        _sprites.SetOffset((uid, sprite), lean.Applied);
    }

    private void Restore(Lean lean)
    {
        if (lean.Body is { } uid && TryComp<SpriteComponent>(uid, out var sprite) && sprite.Offset == lean.Applied)
            _sprites.SetOffset((uid, sprite), lean.Baseline);
        RestoreLayers(lean);
        lean.Smoothed = Vector2.Zero;
        lean.Body = null;
        lean.Strength = 0;
    }

    private void StopMotion()
    {
        _motion = null;
        Restore(_self);
        Restore(_partner);
        Restore(_furniture);
    }
}

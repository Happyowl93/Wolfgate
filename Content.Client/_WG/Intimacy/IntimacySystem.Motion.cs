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
        if (!IsOpen || elapsed >= 60 || !Exists(a) || !Exists(b))
        {
            StopMotion();
            return;
        }

        var delta = _transform.GetWorldPosition(b) - _transform.GetWorldPosition(a);
        if (view.PartnerInitiated)
            delta = -delta;
        var distance = delta.Length();
        var axis = distance > 0.01f ? delta / distance : Vector2.Zero;
        var phase = MathF.Tau * elapsed * 1000 / view.IntervalMs;
        var wave = 0.5f - 0.5f * MathF.Cos(phase);
        var amount = view.Intensity switch
        {
            InteractionIntensity.Gentle => 0.04f,
            InteractionIntensity.Strong => 0.09f,
            _ => 0.065f,
        };
        var action = _proto.Index<IntimacyActionPrototype>(view.Action!);
        var side = new Vector2(axis.Y, -axis.X);
        if (distance < 0.01f)
            side = Vector2.UnitX;
        var reach = Math.Min(amount, distance * 0.2f);
        var swing = MathF.Sin(phase);
        var lift = Vector2.UnitY * amount;
        var offset = axis * reach * (0.25f + wave * 0.75f);
        var movement = action.Style switch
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
        var response = -movement * 0.65f;
        Apply(_self, a, view.Posture, view.PartnerInitiated ? response : movement, frameTime);
        if (!view.Solo)
            Apply(_partner, b, view.PartnerPosture, view.PartnerInitiated ? movement : response, frameTime);
        if (TryGetEntity(view.Furniture, out var furniture))
            Apply(_furniture, furniture.Value, null, lift * (swing * 0.28f), frameTime);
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

        var rotation = _transform.GetWorldRotation(uid);
        if (sprite.SnapCardinals)
            rotation -= rotation.GetCardinalDir().ToAngle();
        var local = (sprite.NoRotation ? _eye.CurrentEye.Rotation : -rotation).RotateVec(world);
        lean.Body = uid;
        lean.Applied = lean.Baseline + local * lean.Strength;
        _sprites.SetOffset((uid, sprite), lean.Applied);
    }

    private void Restore(Lean lean)
    {
        if (lean.Body is { } uid && TryComp<SpriteComponent>(uid, out var sprite) && sprite.Offset == lean.Applied)
            _sprites.SetOffset((uid, sprite), lean.Baseline);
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

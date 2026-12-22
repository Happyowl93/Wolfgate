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
        var distance = delta.Length();
        var axis = distance > 0.01f ? delta / distance : Vector2.Zero;
        var phase = MathF.Tau * elapsed * 1000 / IntimacyActionPrototype.PeriodMs(view.Pace);
        var wave = 0.5f - 0.5f * MathF.Cos(phase);
        var amount = view.Intensity switch
        {
            InteractionIntensity.Gentle => 0.04f,
            InteractionIntensity.Strong => 0.09f,
            _ => 0.065f,
        };
        var offset = axis * Math.Min(amount, distance * 0.2f) * (0.35f + wave * 0.65f);
        var rise = Vector2.UnitY * (wave * 0.018f);
        Apply(_self, a, view.Posture, rise + offset, frameTime);
        Apply(_partner, b, view.PartnerPosture, rise - offset, frameTime);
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
    }
}

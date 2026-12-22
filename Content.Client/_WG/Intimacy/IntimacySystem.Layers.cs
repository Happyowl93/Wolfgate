using System.Linq;
using System.Numerics;
using Content.Shared._WG.Intimacy;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Robust.Client.GameObjects;
using Layer = Content.Shared.Humanoid.HumanoidVisualLayers;

namespace Content.Client._WG.Intimacy;

public sealed partial class IntimacySystem
{
    private static readonly Layer[] BodyLayers =
    {
        Layer.Head, Layer.Hair, Layer.FacialHair, Layer.Snout, Layer.Eyes, Layer.Chest, Layer.Breasts,
        Layer.HeadTop, Layer.HeadSide, Layer.Special, Layer.Tail, Layer.TailBehind, Layer.TailOversuit,
        Layer.TailExtras, Layer.Wings, Layer.LArm, Layer.RArm, Layer.LArmExtension, Layer.RArmExtension,
        Layer.LHand, Layer.RHand, Layer.LLeg, Layer.RLeg, Layer.LFoot, Layer.RFoot, Layer.UndergarmentTop,
    };

    private static readonly (string Key, Layer Part)[] Clothing =
    {
        ("head-0", Layer.Head), ("eyes-0", Layer.Eyes), ("mask-0", Layer.Snout),
        ("neck-0", Layer.Chest), ("jumpsuit-0", Layer.Chest), ("outerClothing-0", Layer.Chest),
        ("gloves-0", Layer.LHand), ("shoes-0", Layer.LFoot),
    };

    private sealed class Part(SpriteComponent.Layer layer, Layer slot)
    {
        public readonly Layer Slot = slot;
        public Vector2 Base = layer.Offset;
        public Vector2 Applied = layer.Offset;
        public Angle Rotation = layer.Rotation;
        public Angle AppliedRotation = layer.Rotation;
        public Color Tint = layer.Color;
        public Color AppliedTint = layer.Color;
        public Vector2 Shift;
        public float Tilt;
        public bool Seen;
    }

    /// <summary>Move the actual body, marking and clothing layers around small local joint pivots.</summary>
    private void AnimateLayers(Lean lean, EntityUid uid, MotionState state, InteractionStyle style,
        float phase, float elapsed, float strength, PairPose pose, bool hold, bool paused, float frameTime)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite) || !TryComp<HumanoidAppearanceComponent>(uid, out var body))
            return;

        var breath = MathF.Sin(elapsed * (state.Stage == ReactionStage.Peak ? 4.7f : 2.45f));
        var beat = paused ? 0f : MathF.Sin(phase);
        var reach = paused ? 0f : (0.5f - 0.5f * MathF.Cos(phase));
        var flick = paused ? 0f : MathF.Pow(MathF.Max(0, MathF.Sin(elapsed * 2.35f)), 8);
        var low = pose is PairPose.Kneeling or PairPose.AllFours;
        var leanIn = pose is PairPose.Leaning or PairPose.AllFours or PairPose.Behind;
        var ease = 1 - MathF.Exp(-14 * frameTime);
        var amplitude = strength * lean.Strength;
        foreach (var part in lean.Parts.Values)
            part.Seen = false;

        foreach (var slot in BodyLayers)
        {
            if (_sprites.LayerMapTryGet((uid, sprite), slot, out var i, false))
                Move(i, slot);
        }
        foreach (var (key, slot) in Clothing)
        {
            if (_sprites.LayerMapTryGet((uid, sprite), key, out var i, false))
                Move(i, slot);
        }
        foreach (var key in body.ClientMarkingLayers)
        {
            if (!_sprites.LayerMapTryGet((uid, sprite), key, out var i, false) || sprite[i] is not SpriteComponent.Layer layer)
                continue;
            if (lean.Parts.TryGetValue(layer, out var existing))
                Move(i, existing.Slot);
            else if (key.IndexOf('-') is var split && split > 0
                && _proto.TryIndex<MarkingPrototype>(key[..split], out var marking))
                Move(i, marking.BodyPart);
        }

        foreach (var (layer, part) in lean.Parts)
        {
            if (part.Seen)
                continue;
            if (sprite.AllLayers.Contains(layer))
                ResetPart(layer, part);
            lean.Parts.Remove(layer);
        }

        void Move(int i, Layer slot)
        {
            if (sprite[i] is not SpriteComponent.Layer { Visible: true } layer)
                return;
            if (!lean.Parts.TryGetValue(layer, out var part))
                lean.Parts.Add(layer, part = new Part(layer, slot));
            if (part.Seen)
                return;
            part.Seen = true;
            var shift = Vector2.Zero;
            var pivot = Vector2.Zero;
            var tilt = 0f;
            var sign = slot is Layer.LArm or Layer.LArmExtension or Layer.LHand or Layer.LLeg or Layer.LFoot ? 1f : -1f;
            switch (slot)
            {
                case Layer.Head or Layer.Hair or Layer.FacialHair or Layer.Snout or Layer.Eyes
                    or Layer.HeadTop or Layer.HeadSide or Layer.Special:
                    pivot = new Vector2(0, 0.18f);
                    tilt = (style == InteractionStyle.Kiss ? 0.11f : 0.035f) * beat + (leanIn ? 0.08f : 0);
                    shift.Y = breath * 0.008f - (low ? 0.025f : 0);
                    if (state.Species != SpeciesReaction.None && slot is Layer.HeadTop or Layer.HeadSide or Layer.Special)
                        tilt += flick * 0.15f;
                    if (slot == Layer.Snout && state.Species == SpeciesReaction.Reptile)
                        shift.Y -= flick * 0.024f;
                    break;
                case Layer.Chest or Layer.Breasts or Layer.UndergarmentTop:
                    shift.Y = breath * 0.009f - (low ? 0.016f : 0);
                    tilt = (leanIn ? 0.075f : 0) + beat * 0.018f;
                    break;
                case Layer.LArm or Layer.RArm or Layer.LHand or Layer.RHand:
                    pivot = new Vector2(sign * 0.115f, 0.13f);
                    tilt = sign * ((hold ? 0.24f : 0.035f) + reach * (style == InteractionStyle.Massage ? 0.18f : 0.09f));
                    shift.Y = hold ? 0.065f : 0.016f * reach;
                    if (slot is Layer.LHand or Layer.RHand)
                    {
                        shift.Y += (!paused && style == InteractionStyle.Buzz ? 0.009f * MathF.Sin(phase * 5) : 0.012f * beat);
                        if (state.Species == SpeciesReaction.Feline && style == InteractionStyle.Pulse)
                            shift.Y += sign * beat * 0.029f;
                    }
                    break;
                case Layer.LLeg or Layer.RLeg or Layer.LFoot or Layer.RFoot:
                    pivot = new Vector2(0, -0.07f);
                    tilt = sign * (low ? 0.2f : beat * 0.026f);
                    shift.Y = low ? 0.07f : 0.008f * beat * sign;
                    break;
                case Layer.Tail or Layer.TailBehind or Layer.TailExtras or Layer.TailOversuit:
                    pivot = new Vector2(0, -0.09f);
                    if (state.Species == SpeciesReaction.Moth)
                        tilt = flick * 0.13f;
                    else if (state.Species != SpeciesReaction.None)
                        tilt = !paused && state.Species == SpeciesReaction.Canine ? 0.19f * MathF.Sin(phase * 2) : beat * 0.14f;
                    break;
                case Layer.Wings or Layer.LArmExtension or Layer.RArmExtension:
                    if (state.Species != SpeciesReaction.None)
                        tilt = sign * (flick * 0.19f + beat * 0.05f);
                    break;
            }

            if (layer.Offset != part.Applied)
                part.Base = layer.Offset;
            if (layer.Rotation != part.AppliedRotation)
                part.Rotation = layer.Rotation;
            if (layer.Color != part.AppliedTint)
                part.Tint = layer.Color;
            part.Shift = Vector2.Lerp(part.Shift, shift * amplitude, ease);
            part.Tilt += (tilt * amplitude - part.Tilt) * ease;
            var turn = new Angle(part.Tilt);
            part.Applied = part.Base + part.Shift + pivot - turn.RotateVec(pivot);
            part.AppliedRotation = part.Rotation + turn;
            part.AppliedTint = state.Species switch
            {
                SpeciesReaction.Slime => Color.InterpolateBetween(part.Tint, Color.Aqua, 0.065f * (1 + breath)),
                SpeciesReaction.Synthetic when slot == Layer.Eyes => Color.InterpolateBetween(part.Tint, Color.Cyan, 0.25f * (1 + beat)),
                _ => part.Tint,
            };
            _sprites.LayerSetOffset(layer, part.Applied);
            _sprites.LayerSetRotation(layer, part.AppliedRotation);
            if (layer.Color != part.AppliedTint)
                _sprites.LayerSetColor(layer, part.AppliedTint);
            part.Applied = layer.Offset;
            part.AppliedRotation = layer.Rotation;
        }
    }

    private void ResetPart(SpriteComponent.Layer layer, Part part)
    {
        if (layer.Offset == part.Applied)
            _sprites.LayerSetOffset(layer, part.Base);
        if (layer.Rotation == part.AppliedRotation)
            _sprites.LayerSetRotation(layer, part.Rotation);
        if (layer.Color == part.AppliedTint)
            _sprites.LayerSetColor(layer, part.Tint);
    }

    private void RestoreLayers(Lean lean)
    {
        if (lean.Body is { } uid && TryComp<SpriteComponent>(uid, out var sprite))
        {
            foreach (var item in sprite.AllLayers)
            {
                if (item is SpriteComponent.Layer layer && lean.Parts.TryGetValue(layer, out var part))
                    ResetPart(layer, part);
            }
        }
        lean.Parts.Clear();
    }
}

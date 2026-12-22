using System.Numerics;
using Content.Client._WG.EnergyShield;
using Content.Shared._WG.Intimacy;
using Content.Shared.Humanoid;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client._WG.Intimacy;

public sealed partial class IntimacySystem
{
    [Dependency] private WGEnergyShieldSkinSystem _placement = default!;
    private const string StainPass = "WGInteractionStains";
    private readonly Dictionary<EntityUid, (ShaderInstance Shader, TimeSpan Until)> _marks = new();

    /// <summary>Renew only while the server is still authorizing this viewer.</summary>
    private void OnResidue(InteractionResidue residue)
    {
        if (!_consent.CanNameFluids() || !TryGetEntity(residue.Body, out var entity)
            || !TryComp<SpriteComponent>(entity, out var sprite))
            return;

        var uid = entity.Value;
        if (!_marks.TryGetValue(uid, out var entry))
        {
            entry.Shader = _proto.Index<ShaderPrototype>(StainPass).InstanceUnique();
            _placement.PlaceSpriteDefault((uid, sprite), entry.Shader);
        }
        if (!_sprites.HasPostShader((uid, sprite), StainPass))
        {
            _sprites.SetPostShader((uid, sprite), new SpriteComponent.PostShaderArgs(StainPass, entry.Shader)
            {
                Before = new[] { "interaction-outline", "TileEntityShader", WGEnergyShieldSkinSystem.Pass, "Stealth" },
                RaiseShaderEvent = true,
            });
        }
        entry.Shader.SetParameter("body_tint", StainTint(residue.Skin));
        entry.Shader.SetParameter("face_tint", StainTint(residue.Face));
        _marks[uid] = (entry.Shader, _timing.CurTime + TimeSpan.FromSeconds(1.3));
    }

    private static Color StainTint(InteractionStain? stain) => stain is { } mark
        ? (mark.Clear ? Color.FromHex("#B3E3FF") : Color.FromHex("#FFFAE3"))
            .WithAlpha(mark.Dry ? 0.39f : mark.Clear ? 0.60f : 0.83f)
        : Color.Transparent;

    /// <summary>Undo the sprite transform so the stain stays in the same pixels through motion and scaling.</summary>
    private void OnStainDraw(Entity<SpriteComponent> ent, ref BeforePostShaderRenderEvent args)
    {
        if (args.Id != StainPass)
            return;

        _placement.PlaceSprite(ent.Owner, args, entitySpace: true);
        var sprite = ent.Comp;
        var angle = _transform.GetWorldRotation(ent.Owner) + (args.Viewport.Eye?.Rotation ?? Angle.Zero);
        var facing = sprite.EnableDirectionOverride ? sprite.DirectionOverride : angle.GetCardinalDir();
        var humanoid = HasComp<HumanoidAppearanceComponent>(ent.Owner);
        var profile = !humanoid ? 0f : facing switch
        {
            Direction.East => 1f,
            Direction.West => -1f,
            Direction.North => 2f,
            _ => 0f,
        };
        var local = sprite.LocalMatrix;
        if (!sprite.NoRotation && sprite.SnapCardinals)
            local *= Matrix3x2.CreateRotation(-(float) angle.RoundToCardinalAngle().Theta);
        if (!Matrix3x2.Invert(local, out var inverse))
            inverse = Matrix3x2.Identity;

        var shader = args.Shader;
        shader.SetParameter("inverse_x", new Vector3(inverse.M11, inverse.M21, inverse.M31 * EyeManager.PixelsPerMeter));
        shader.SetParameter("inverse_y", new Vector3(inverse.M12, inverse.M22, inverse.M32 * EyeManager.PixelsPerMeter));
        shader.SetParameter("upright", sprite.NoRotation ? 1f : 0f);
        shader.SetParameter("profile_dir", profile);
    }

    private void ExpireStains(bool all = false)
    {
        if (_marks.Count == 0)
            return;

        all |= !_consent.CanNameFluids();
        foreach (var (uid, entry) in _marks)
        {
            if (!all && _timing.CurTime < entry.Until && Exists(uid))
                continue;
            if (TryComp<SpriteComponent>(uid, out var sprite))
                _sprites.RemovePostShader((uid, sprite), StainPass);
            entry.Shader.Dispose();
            _marks.Remove(uid);
        }
    }
}

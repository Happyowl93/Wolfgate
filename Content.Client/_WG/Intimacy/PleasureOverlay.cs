using Content.Shared._WG.Intimacy;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._WG.Intimacy;

/// <summary>Private world effect driven by the owner's panel, independent of nearby cues.</summary>
public sealed partial class PleasureOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IConfigurationManager _config = default!;

    private static readonly ProtoId<ShaderPrototype> ShaderId = "WGIntimacyPleasure";
    private readonly ShaderInstance _shader;
    private EntityUid? _owner;
    private float _target;
    private float _level;
    private const float Duration = 2.4f;
    private float _elapsed = Duration;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => Warmth > 0 || Surge > 0;

    /// <summary>Strength and reach of the corner tint.</summary>
    public float Warmth => Smooth((_level - 0.15f) / 0.85f);

    /// <summary>Soft focus in the last quarter of the meter.</summary>
    public float Blur => Smooth((_level - 0.75f) / 0.25f) * (1f - Surge);

    /// <summary>Release colour envelope, peaking at 280 milliseconds.</summary>
    public float Surge => Smooth(_elapsed / 0.28f) * Smooth((Duration - _elapsed) / (Duration - 0.28f));

    public PleasureOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _prototypes.Index(ShaderId).InstanceUnique();
    }

    private static float Smooth(float value)
    {
        var t = Math.Clamp(value, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    internal void Clear()
    {
        _target = _level = 0;
        _elapsed = Duration;
        _owner = null;
    }

    internal void Apply(IntimacyView view)
    {
        if (_owner != _player.LocalEntity)
            Clear();
        _owner = _player.LocalEntity;
        _target = view.Phase == IntimacyPhase.Active && !view.Paused ? view.Pleasure / 100f : 0f;
        if (view.Released)
        {
            _elapsed = 0f;
            _level = 1f;
        }
    }

    /// <summary>Interpolate between action ticks and let focus return as colour peaks.</summary>
    internal void Advance(float dt)
    {
        if (_owner == null)
            return;
        if (_owner != _player.LocalEntity || _config.GetCVar(CCVars.ReducedMotion)
            || !_config.GetCVar(InteractionPreferences.ScreenEffects))
        {
            Clear();
            return;
        }

        _elapsed = Math.Min(Duration, _elapsed + dt);
        var rate = _elapsed < Duration ? 1.35f : 6f;
        _level += (_target - _level) * (1f - MathF.Exp(-rate * dt));
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args) =>
        RequestScreenTexture && _owner == _player.LocalEntity
        && _entities.TryGetComponent(_owner, out EyeComponent? eye) && eye.Eye == args.Viewport.Eye;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("warmth", Warmth);
        _shader.SetParameter("focusLoss", Blur);
        _shader.SetParameter("surge", Surge);
        var handle = args.WorldHandle;
        handle.UseShader(_shader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }
}

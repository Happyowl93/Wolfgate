using System.Numerics;
using Content.Shared._WG.BioAugments;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._WG.BioAugments;

/// <summary>Register the local patient's reserve display.</summary>
public sealed partial class WGBioOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new WGBioOverlay());
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<WGBioOverlay>();
        base.Shutdown();
    }
}

/// <summary>Draw a fuel gauge and the minutes left at the current stage mix.</summary>
public sealed partial class WGBioOverlay : Overlay
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IResourceCache _resources = default!;

    private readonly Font _font;
    private string _last = "";
    private string _text = "";
    private float _fill;
    private int _rate;
    private Color _color;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public WGBioOverlay()
    {
        IoCManager.InjectDependencies(this);
        _font = new VectorFont(_resources.GetResource<FontResource>("/Fonts/RobotoMono/RobotoMono-Bold.ttf"), 10);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (!_entities.TryGetComponent<WGBioStatusComponent>(_player.LocalEntity, out var status) || status.State == "")
            return;
        if (_last != status.State || _rate != status.Rate)
        {
            _last = status.State;
            var state = WGBioReserve.Read(_last, _proto);
            _rate = status.Rate;
            _text = state.Status(_proto, _rate);
            _fill = state.Fuel / (float) WGBioReserve.Capacity;
            _color = state.DormantTicks > 0 ? Color.LightBlue : _fill < 0.2f ? Color.OrangeRed : Color.Aquamarine;
        }

        var scale = (args.ViewportControl as Control)?.UIScale ?? 1f;
        var pos = new Vector2(args.ViewportBounds.Left + 12 * scale, args.ViewportBounds.Top + 48 * scale);
        var handle = args.ScreenHandle;
        var width = handle.GetDimensions(_font, _text, scale).X;
        handle.DrawRect(UIBox2.FromDimensions(pos, new Vector2(width + 12 * scale, 24 * scale)), Color.Black.WithAlpha(0.7f));
        handle.DrawString(_font, pos + new Vector2(6, 2) * scale, _text, scale, _color);
        handle.DrawRect(UIBox2.FromDimensions(pos + new Vector2(6, 20) * scale, new Vector2(width * _fill, 2 * scale)), _color);
    }
}

using Content.Shared._WG.CCVar;
using Content.Shared._WG.Numob;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Client._WG.Numob;

/// <summary>Shows the numob debug overlay while its cvar is on and keeps the text the server sends.</summary>
public sealed partial class NumobDebugSystem : EntitySystem
{
    [Dependency] private IClientNetManager _net = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IResourceCache _cache = default!;

    /// <summary>Debug text per mob from the last server message.</summary>
    public readonly Dictionary<EntityUid, string> Text = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<NumobDebugMessage>(OnMessage);
        SubscribeLocalEvent<LocalPlayerAttachedEvent>(OnAttached);
        Subs.CVar(_cfg, NumobCVars.NumobOverlay, OnToggle);
    }

    private void OnAttached(LocalPlayerAttachedEvent args)
    {
        Text.Clear();
        if (!_cfg.GetCVar(NumobCVars.NumobOverlay))
            return;

        if (!_overlay.HasOverlay<NumobDebugOverlay>())
            _overlay.AddOverlay(new NumobDebugOverlay(EntityManager, _cache, this));

        RaiseNetworkEvent(new RequestNumobDebugMessage { Enabled = true });
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<NumobDebugOverlay>();
    }

    private void OnToggle(bool enabled)
    {
        Text.Clear();

        if (enabled)
            _overlay.AddOverlay(new NumobDebugOverlay(EntityManager, _cache, this));
        else
            _overlay.RemoveOverlay<NumobDebugOverlay>();

        // Off a server there is nobody to ask. Attaching to a body asks again.
        if (_net.IsConnected)
            RaiseNetworkEvent(new RequestNumobDebugMessage { Enabled = enabled });
    }

    private void OnMessage(NumobDebugMessage msg)
    {
        Text.Clear();

        foreach (var (net, text) in msg.Text)
        {
            if (TryGetEntity(net, out var uid))
                Text[uid.Value] = text;
        }
    }
}

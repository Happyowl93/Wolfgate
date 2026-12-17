using Content.Client._WG.EnergyShield;
using Content.Shared._WG.Liquids;
using Content.Shared._WG.Wolfmed.Gore;
using Content.Shared.Item;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._WG.Liquids;

/// <summary>One masked pass on the composed sprite, before refraction, shields and cloaking.</summary>
public sealed partial class WGCoatingVisualsSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private WGEnergyShieldSkinSystem _placement = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private IOverlayManager _overlays = default!;

    private const string Pass = "WGCoating";
    private readonly Dictionary<EntityUid, ShaderInstance> _instances = new();
    private readonly HashSet<EntityUid> _changed = new();
    private readonly SpriteComponent.PostShaderEntry[] _icon = new SpriteComponent.PostShaderEntry[1];
    private WGSplashOverlay _splash = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCoatingComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<WGCoatingComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<WGCoatingComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<WGCoatingComponent, BeforePostShaderRenderEvent>(OnDraw);
        SubscribeNetworkEvent<WGSplashEvent>(OnSplash);
        SubscribeNetworkEvent<WolfmedSprayEvent>(ev =>
        {
            if (TryGetEntity(ev.Parent, out var parent))
                _splash.Add(parent.Value, ev);
        });
        _overlays.AddOverlay(_splash = new WGSplashOverlay());
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<WGSplashOverlay>();
        foreach (var shader in _instances.Values)
            shader.Dispose();
        _instances.Clear();
        base.Shutdown();
    }

    private void OnStartup(Entity<WGCoatingComponent> ent, ref ComponentStartup ev) => _changed.Add(ent);
    private void OnState(Entity<WGCoatingComponent> ent, ref AfterAutoHandleStateEvent ev) => _changed.Add(ent);
    private void OnShutdown(Entity<WGCoatingComponent> ent, ref ComponentShutdown ev)
    {
        _changed.Remove(ent);
        Release(ent);
    }

    private void Release(EntityUid uid)
    {
        if (!_instances.Remove(uid, out var shader))
            return;
        if (TryComp<SpriteComponent>(uid, out var sprite))
            _sprites.RemovePostShader((uid, sprite), Pass);
        shader.Dispose();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        _splash.ExpireBlood();
        foreach (var uid in _changed)
        {
            if (!TryComp<WGCoatingComponent>(uid, out var comp) || comp.Visible.Coverage <= 0 ||
                !TryComp<SpriteComponent>(uid, out var sprite))
            {
                Release(uid);
                continue;
            }

            if (!_instances.TryGetValue(uid, out var shader))
            {
                shader = _proto.Index<ShaderPrototype>(Pass).InstanceUnique();
                _instances.Add(uid, shader);
                _sprites.SetPostShader((uid, sprite), new SpriteComponent.PostShaderArgs(Pass, shader)
                {
                    Before = new[] { "TileEntityShader", WGEnergyShieldSkinSystem.Pass, "Stealth" },
                    RaiseShaderEvent = true,
                });
            }

            _placement.PlaceSpriteDefault((uid, sprite), shader);
            var stain = comp.Visible;
            shader.SetParameter("tint", stain.Tint);
            shader.SetParameter("face", stain.Face);
            shader.SetParameter("coverage", stain.Coverage);
            shader.SetParameter("seed", stain.Seed);
            shader.SetParameter("finish", (float) stain.Finish);
        }
        _changed.Clear();
    }

    private void OnDraw(Entity<WGCoatingComponent> ent, ref BeforePostShaderRenderEvent args)
    {
        if (args.Id != Pass)
            return;
        _placement.PlaceSprite(ent, args);
        SetWetness(ent.Comp.Visible, args.Shader);
    }

    private void SetWetness(WGStain stain, ShaderInstance shader)
    {
        var left = stain.WetUntil == TimeSpan.MaxValue
            ? 2f + (float) (60 - _time.CurTime.TotalSeconds % 60)
            : (float) (stain.WetUntil - _time.CurTime).TotalSeconds;
        var fade = stain.Finish == WGFinish.Acid ? 1f : 7f;
        shader.SetParameter("wet", Math.Clamp(left / fade, 0f, 1f));
        shader.SetParameter("phase", Math.Max(0f, left));
    }

    /// <summary>GUI draws skip world shader events. Supply only the stain for the immediate icon draw.</summary>
    public IReadOnlyList<SpriteComponent.PostShaderEntry>? InventoryPass(EntityUid uid)
    {
        if (!_instances.TryGetValue(uid, out var shader) || !HasComp<ItemComponent>(uid) ||
            !TryComp<WGCoatingComponent>(uid, out var coat) || !TryComp<SpriteComponent>(uid, out var sprite))
            return null;

        var entries = _sprites.GetPostShaders(sprite);
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Id != Pass)
                continue;
            _placement.PlaceSpriteDefault((uid, sprite), shader);
            SetWetness(coat.Visible, shader);
            _icon[0] = entries[i];
            return _icon;
        }
        return null;
    }

    private void OnSplash(WGSplashEvent ev)
    {
        if (TryGetEntity(ev.Grid, out var grid))
            _splash.Add(grid.Value, ev);
    }
}

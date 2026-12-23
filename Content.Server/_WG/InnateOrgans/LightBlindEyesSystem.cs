using Content.Server._Starlight.Shadekin;
using Content.Shared._WG.InnateOrgans;
using Content.Shared.Eye.Blinding.Systems;
using Content.Shared.Overlays;
using Content.Shared.Popups;
using Robust.Shared.Timing;

namespace Content.Server._WG.InnateOrgans;

/// <summary>Blurs the sight of eyes made for the dark by how much light falls on them.</summary>
public sealed partial class LightBlindEyesSystem : EntitySystem
{
    [Dependency] private BlurryVisionSystem _blur = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ShadekinSystem _light = default!;
    [Dependency] private ShadedEyesSystem _shade = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGLightBlindEyesComponent, GetBlurEvent>(OnGetBlur);
        SubscribeLocalEvent<WGLightBlindEyesComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnGetBlur(Entity<WGLightBlindEyesComponent> ent, ref GetBlurEvent args)
    {
        args.Blur += ent.Comp.Blur;
    }

    private void OnShutdown(Entity<WGLightBlindEyesComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent))
            SetBlur(ent, 0f);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<WGLightBlindEyesComponent>();
        while (query.MoveNext(out var uid, out var eyes))
        {
            if (_timing.CurTime < eyes.NextCheck)
                continue;

            eyes.NextCheck = _timing.CurTime + eyes.Interval;
            SetBlur((uid, eyes), _shade.Shade(uid) ? 0f : BlurAt((uid, eyes), _light.GetLightExposure(uid)));
        }
    }

    /// <summary>The blur an amount of light gives, in half steps so that walking about doesn't change it all the time.</summary>
    public float BlurAt(Entity<WGLightBlindEyesComponent> ent, float light)
    {
        var over = MathF.Min((light - ent.Comp.Threshold) * ent.Comp.BlurPerLight, ent.Comp.MaxBlur);
        if (over <= 0f)
            return 0f;

        var night = TryComp<NightVisionComponent>(ent, out var vision) && vision.Enabled ? ent.Comp.NightVisionBlur : 0f;
        return MathF.Ceiling((over + night) * 2f) / 2f;
    }

    private void SetBlur(Entity<WGLightBlindEyesComponent> ent, float blur)
    {
        if (MathHelper.CloseTo(ent.Comp.Blur, blur))
            return;

        if (ent.Comp.Blur == 0f)
            _popup.PopupEntity(Loc.GetString("wg-light-blind"), ent, ent, PopupType.SmallCaution);

        ent.Comp.Blur = blur;
        _blur.UpdateBlurMagnitude(ent.Owner);
    }
}

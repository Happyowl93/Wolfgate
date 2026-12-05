using Content.Client._WG.Augments.UI;
using Content.Shared._White.Overlays;
using Content.Shared._WG.Augments;
using Robust.Client.Graphics;
using Robust.Client.Player;

namespace Content.Client._WG.Augments;

/// <summary>Keeps the thermal wash in step with the eyes, pulses their thermal and plays the swap glitch for the local player.</summary>
public sealed partial class WGThermalTintsVisualsSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;

    private WGThermalGlitchOverlay _glitch = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGThermalTintsComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<WGThermalTintsComponent, WGThermalTintSwappedEvent>(OnSwapped);

        _glitch = new WGThermalGlitchOverlay();
        _overlays.AddOverlay(_glitch);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_glitch);
    }

    /// <summary>
    /// Fires the local player's thermal pulses: one as thermal comes on, then one every interval. The thermal vision
    /// fades each out itself; this only cuts a pulse short when thermal goes off.
    /// </summary>
    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (!TryComp<WGThermalTintsComponent>(_player.LocalEntity, out var eyes)
            || !TryComp<ThermalVisionComponent>(_player.LocalEntity, out var thermal))
            return;

        if (thermal.PulseTime != eyes.PulseFade)
        {
            thermal.PulseTime = eyes.PulseFade;
            thermal.PulseAccumulator = eyes.PulseFade;
        }

        if (thermal.PulseTime <= 0f)
            return;

        var uid = _player.LocalEntity.Value;
        if (!thermal.IsActive)
        {
            if (eyes.PulseElapsed == null)
                return;

            eyes.PulseElapsed = null;
            if (thermal.PulseAccumulator >= thermal.PulseTime)
                return;

            thermal.PulseAccumulator = thermal.PulseTime;
            var off = new SwitchableOverlayToggledEvent(uid, false);
            RaiseLocalEvent(uid, ref off);
            return;
        }

        eyes.PulseElapsed = eyes.PulseElapsed is { } elapsed ? elapsed + frameTime : eyes.PulseInterval;
        if (eyes.PulseElapsed < eyes.PulseInterval)
            return;

        eyes.PulseElapsed = 0f;
        thermal.PulseAccumulator = 0f;
    }

    private void OnState(Entity<WGThermalTintsComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (TryComp<ThermalVisionComponent>(ent, out var thermal))
            WGThermalTintsSystem.ApplyTint(ent.Comp, thermal);
    }

    private void OnSwapped(Entity<WGThermalTintsComponent> ent, ref WGThermalTintSwappedEvent args)
    {
        if (ent.Owner == _player.LocalEntity)
            _glitch.Start(args.Color);
    }
}

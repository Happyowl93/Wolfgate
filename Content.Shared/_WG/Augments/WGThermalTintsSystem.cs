using Content.Shared._White.Overlays;
using Content.Shared.Actions;
using Content.Shared.NightVision;
using Content.Shared.Overlays;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._WG.Augments;

/// <summary>
/// Runs <see cref="WGThermalTintsComponent"/> eyes: one action cycles the body's night vision through its phosphors,
/// the other switches its pulsed thermal vision.
/// </summary>
public sealed partial class WGThermalTintsSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedNightVisionSystem _nightVision = default!;
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>The colour of the swap glitch when a vision switches off.</summary>
    private static readonly Color OffColor = Color.FromHex("#9aa3a8");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGThermalTintsComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<WGThermalTintsComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<WGThermalTintsComponent, WGCycleThermalTintEvent>(OnCycle);
        SubscribeLocalEvent<WGThermalTintsComponent, WGToggleThermalPulseEvent>(OnToggleThermal);
    }

    private void OnMapInit(Entity<WGThermalTintsComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.Action);
        _actions.AddAction(ent, ref ent.Comp.ThermalActionEntity, ent.Comp.ThermalAction);
    }

    private void OnShutdown(Entity<WGThermalTintsComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
        _actions.RemoveAction(ent.Owner, ent.Comp.ThermalActionEntity);
    }

    private void OnCycle(Entity<WGThermalTintsComponent> ent, ref WGCycleThermalTintEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        var next = ent.Comp.Index + 1 < ent.Comp.Phosphors.Count ? ent.Comp.Index + 1 : -1;
        SetPhosphor(ent, next);
        Switched(ent, next < 0 ? null : ent.Comp.Phosphors[next]);
    }

    private void OnToggleThermal(Entity<WGThermalTintsComponent> ent, ref WGToggleThermalPulseEvent args)
    {
        if (args.Handled || !TryComp<ThermalVisionComponent>(ent, out var thermal))
            return;

        args.Handled = true;
        var on = !ent.Comp.Thermal;
        SetThermal(ent, on, thermal);
        Switched(ent, on ? ent.Comp.ThermalColor : null);
    }

    /// <summary>Plays the switch sounds and glitch in the new vision's colour, or the off colour for null.</summary>
    private void Switched(Entity<WGThermalTintsComponent> ent, Color? color)
    {
        if (!_timing.IsFirstTimePredicted)
            return;

        if (color == null)
        {
            _audio.PlayLocal(ent.Comp.OffSound, ent, ent);
        }
        else
        {
            _audio.PlayLocal(ent.Comp.SwapSound, ent, ent);
            _audio.PlayLocal(ent.Comp.ChirpSound, ent, ent);
        }

        var swapped = new WGThermalTintSwappedEvent(color ?? OffColor);
        RaiseLocalEvent(ent, ref swapped);
    }

    /// <summary>Sets the night vision to a phosphor, or off for -1.</summary>
    public void SetPhosphor(Entity<WGThermalTintsComponent> ent, int index)
    {
        ent.Comp.Index = index;
        Dirty(ent);

        if (!TryComp<NightVisionComponent>(ent, out var night))
            return;

        var on = index >= 0 && index < ent.Comp.Phosphors.Count;
        if (on && night.PhosphorColor != ent.Comp.Phosphors[index])
        {
            night.PhosphorColor = ent.Comp.Phosphors[index];
            Dirty(ent, night);
        }

        _nightVision.SetEnabled((ent, night), on);
    }

    /// <summary>Switches the pulsed thermal on or off.</summary>
    public void SetThermal(Entity<WGThermalTintsComponent> ent, bool on, ThermalVisionComponent thermal)
    {
        ent.Comp.Thermal = on;
        Dirty(ent);
        ApplyTint(ent.Comp, thermal);

        if (thermal.IsActive == on)
        {
            Dirty(ent, thermal);
            return;
        }

        thermal.IsActive = on;
        Dirty(ent, thermal);
        // The thermal vision's own toggle raises this; the client redraws its overlays on it.
        var toggled = new SwitchableOverlayToggledEvent(ent, on);
        RaiseLocalEvent(ent, ref toggled);
    }

    /// <summary>Copies the thermal colours onto the thermal vision. Its wash isn't networked, so the client calls this on state.</summary>
    public static void ApplyTint(WGThermalTintsComponent comp, ThermalVisionComponent thermal)
    {
        thermal.Color = comp.ThermalColor;
        thermal.Tint = comp.ThermalTint;
    }
}

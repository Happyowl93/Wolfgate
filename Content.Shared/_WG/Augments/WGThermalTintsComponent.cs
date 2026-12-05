using System.Numerics;
using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._WG.Augments;

/// <summary>
/// Eyes with two visions, each on its own action, that can run together. Pulsed thermal, on the body's
/// <see cref="Content.Shared._White.Overlays.ThermalVisionComponent"/>, switches on and off; night vision, on its
/// <see cref="Content.Shared.Overlays.NightVisionComponent"/>, cycles off, each phosphor in turn, then off.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class WGThermalTintsComponent : Component
{
    /// <summary>The night-vision phosphors the cycle steps through.</summary>
    [DataField(required: true), AutoNetworkedField]
    public List<Color> Phosphors = new();

    /// <summary>The phosphor in use, or -1 while night vision is off.</summary>
    [DataField, AutoNetworkedField]
    public int Index = -1;

    [DataField]
    public EntProtoId Action = "WGActionCycleThermalTint";

    [ViewVariables]
    public EntityUid? ActionEntity;

    /// <summary>Whether the thermal vision is pulsing.</summary>
    [DataField, AutoNetworkedField]
    public bool Thermal;

    /// <summary>The colour warm bodies are drawn in.</summary>
    [DataField, AutoNetworkedField]
    public Color ThermalColor = Color.FromHex("#ff6a4d");

    /// <summary>The colour the rest of the view is washed towards during a pulse.</summary>
    [DataField, AutoNetworkedField]
    public Vector3 ThermalTint;

    [DataField]
    public EntProtoId ThermalAction = "WGActionToggleThermalPulse";

    [ViewVariables]
    public EntityUid? ThermalActionEntity;

    /// <summary>
    /// Seconds a thermal pulse takes to fade out, or 0 to keep thermal steady. The thermal vision's own
    /// <c>pulseTime</c> isn't networked, so the client copies this onto it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float PulseFade = 2f;

    /// <summary>Seconds from one thermal pulse to the next while thermal is on.</summary>
    [DataField, AutoNetworkedField]
    public float PulseInterval = 4f;

    /// <summary>Client only: seconds since the last pulse, or null while thermal is off.</summary>
    [ViewVariables]
    public float? PulseElapsed;

    /// <summary>Played on every switch to a vision.</summary>
    [DataField]
    public SoundSpecifier? SwapSound = new SoundPathSpecifier("/Audio/_White/Items/Goggles/activate.ogg");

    /// <summary>Played over <see cref="SwapSound"/>: the lens settling on the new vision.</summary>
    [DataField]
    public SoundSpecifier? ChirpSound = new SoundPathSpecifier("/Audio/Machines/scan_finish.ogg",
        AudioParams.Default.WithPitchScale(1.35f).WithVolume(-4f));

    [DataField]
    public SoundSpecifier? OffSound = new SoundPathSpecifier("/Audio/_White/Items/Goggles/deactivate.ogg");
}

/// <summary>Steps the night vision to its next phosphor, or off.</summary>
public sealed partial class WGCycleThermalTintEvent : InstantActionEvent;

/// <summary>Switches the pulsed thermal on or off.</summary>
public sealed partial class WGToggleThermalPulseEvent : InstantActionEvent;

/// <summary>Raised on the body on the client, once, when either vision switches; drives the swap glitch.</summary>
[ByRefEvent]
public readonly record struct WGThermalTintSwappedEvent(Color Color);

using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._WG.EnergyShield;

/// <summary>
/// Turns a Mono personal shield into a Wolfgate energy shield: it stops shots and thrown objects, lets blades and
/// fists through, collapses to EMP and refuses to form over armour heavier than <see cref="MaxArmorClass"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class WGEnergyShieldComponent : Component
{
    /// <summary>Whether shots, beams and thrown objects are stopped. Off for a stamina-only deflector.</summary>
    [DataField]
    public bool BlocksRanged = true;

    /// <summary>Whether stamina from anything but a blade, baton or fist is stopped.</summary>
    [DataField]
    public bool BlocksStamina;

    /// <summary>Charge spent per point of stamina stopped.</summary>
    [DataField]
    public float StaminaCost = 1f;

    /// <summary>Share of its charge the field keeps through an EMP. Zero collapses it.</summary>
    [DataField]
    public float EmpRetention;

    /// <summary>Heaviest outer armour the field still forms over.</summary>
    [DataField]
    public WGShieldArmorClass MaxArmorClass = WGShieldArmorClass.Light;

    /// <summary>The field stops recharging for this long after it takes a hit.</summary>
    [DataField]
    public TimeSpan RechargeDelay = TimeSpan.FromSeconds(4);

    /// <summary>Walk and sprint multiplier for the wearer while the emitter is on.</summary>
    [DataField]
    public float SpeedModifier = 1f;

    [DataField]
    public SoundSpecifier? BlockSound = new SoundCollectionSpecifier("RMCShieldImpact", AudioParams.Default.WithVolume(-4f));

    /// <summary>Played when a blow passes through the field, so wearers learn that melee gets in.</summary>
    [DataField]
    public SoundSpecifier? PassSound = new SoundCollectionSpecifier("RMCShieldImpact",
        AudioParams.Default.WithVolume(-10f).WithPitchScale(0.6f));

    [DataField]
    public SoundSpecifier? CollapseSound = new SoundPathSpecifier("/Audio/_WG/Xenonids/Bullets/shield_break_c1.ogg");

    /// <summary>Body the emitter is running on, set while it is switched on.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? Wearer;

    /// <summary>When the field may start recharging again.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan RechargeAt;

    /// <summary>Charge the field had when last switched off, which it resumes from. Null fills it, as a new or broken field.</summary>
    [DataField]
    public float? Reserve;

    /// <summary>When <see cref="Reserve"/> was taken; it regenerates from then, after <see cref="RechargeAt"/>.</summary>
    [DataField, AutoPausedField]
    public TimeSpan ReserveAt;
}

/// <summary>How heavy a suit of outer armour is, for the energy shield lockout.</summary>
[Serializable, NetSerializable]
public enum WGShieldArmorClass : byte
{
    Light,
    Medium,
    Heavy,
}

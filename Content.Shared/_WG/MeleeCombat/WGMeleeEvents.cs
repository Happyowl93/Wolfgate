using Robust.Shared.Input;
using Robust.Shared.Serialization;

namespace Content.Shared._WG.MeleeCombat;

/// <summary>
/// Raised on the weapon, then on the user, whenever a melee number is read. Traits, augments, gear and skills change
/// <see cref="Value"/> here; nothing in combat reads a number another way.
/// </summary>
[ByRefEvent]
public record struct WGMeleeStatEvent(WGMeleeStat Stat, EntityUid User, EntityUid? Weapon, float Value);

/// <summary>Sent by a client to start winding up a heavy blow with a weapon.</summary>
[Serializable, NetSerializable]
public sealed class WGHeavyWindupStartEvent(NetEntity weapon) : EntityEventArgs
{
    public NetEntity Weapon = weapon;
}

/// <summary>Sent by a client to cycle the held weapon's attack mode, from the HUD.</summary>
[Serializable, NetSerializable]
public sealed class WGCycleMeleeModeEvent : EntityEventArgs;

/// <summary>Raised on a body after it parries, binds, breaks a guard or clashes, for sounds and other reactions.</summary>
[ByRefEvent]
public readonly record struct WGMeleeDefendedEvent(EntityUid Attacker, EntityUid Weapon, WGMeleeDefense Defense);

public enum WGMeleeDefense : byte
{
    Evaded,
    Guarded,
    Parried,
    Deflected,
    Bound,
    Clashed,
    Baited,
}

/// <summary>Melee keys, bound in the human input context.</summary>
[KeyFunctions]
public static class WGMeleeKeys
{
    /// <summary>Held to guard; tapped in time to parry; pressed during a windup to feint.</summary>
    public static readonly BoundKeyFunction WGMeleeGuard = "WGMeleeGuard";

    /// <summary>Dashes the way the body is moving, or back.</summary>
    public static readonly BoundKeyFunction WGMeleeDodge = "WGMeleeDodge";

    /// <summary>Offers an opening at the targeted body part.</summary>
    public static readonly BoundKeyFunction WGMeleeBait = "WGMeleeBait";

    /// <summary>Cycles the held weapon's attack mode.</summary>
    public static readonly BoundKeyFunction WGMeleeCycleMode = "WGMeleeCycleMode";
}

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._WG.MeleeCombat;

/// <summary>
/// A body that fights in melee with guard, parry, dodge, windups, feints and baits. Holds its defensive state, which
/// attackers' clients read to predict how a blow lands.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class WGMeleeCombatantComponent : Component
{
    /// <summary>Base numbers every stat query starts from.</summary>
    [DataField]
    public ProtoId<WGMeleeTuningPrototype> Tuning = "WGMeleeDefault";

    /// <summary>Guard is raised and the body faces its blows.</summary>
    [DataField, AutoNetworkedField]
    public bool Guarding;

    /// <summary>When the guard went up, for feints read against windups.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan GuardRaisedAt;

    /// <summary>When the guard last came down, so a feint still catches a parry tap.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan GuardLoweredAt;

    /// <summary>The guard was raised as a read and can bind; an NPC's reflex guard can't.</summary>
    [DataField, AutoNetworkedField]
    public bool Reading;

    /// <summary>A blow that lands before this is parried.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan ParryWindowEnd;

    /// <summary>Raising guard before this opens no parry window.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan ParryReadyAt;

    /// <summary>Until then the next blow this body lands is a riposte.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan RiposteUntil;

    /// <summary>A won bind widens parries until then.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan BindBonusUntil;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan BindReadyAt;

    /// <summary>The weapon being wound up for a heavy blow, if any.</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? WindupWeapon;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan WindupStart;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan WindupEnd;

    /// <summary>Set while a finished windup's swing resolves, so its damage takes the heavy bonus.</summary>
    [ViewVariables]
    public bool Releasing;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan NextDodge;

    /// <summary>Dodges since the chain last reset; each one costs more.</summary>
    [DataField, AutoNetworkedField]
    public int DodgeChain;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan DodgeChainResetAt;

    /// <summary>Blows miss this body until then.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan EvadeUntil;

    /// <summary>The current dodge hasn't yet paid back stamina for a slipped blow.</summary>
    [DataField, AutoNetworkedField]
    public bool EvadeRefund;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan NextFeint;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan NextBait;

    /// <summary>The guard is dropped as bait until then: a blow thrown from in front bites.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan BaitUntil;

    /// <summary>The attack mode of the blow being taken this tick, for Wolfmed's wound rules.</summary>
    [ViewVariables]
    public WGMeleeModePrototype? IncomingMode;

    [ViewVariables]
    public EntityUid? IncomingTool;

    [ViewVariables]
    public Robust.Shared.Timing.GameTick IncomingTick;

    /// <summary>Server-side: an NPC holds guard until then.</summary>
    [ViewVariables]
    public TimeSpan NpcGuardUntil;
}

/// <summary>
/// Timed melee states on any mob, fighter or beast: exposed after a parry, locked out of attacking, slowed, vulnerable
/// to feints, and how often it has fallen for a bait.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class WGMeleeStatusComponent : Component
{
    /// <summary>Blows on this body hit harder until then, and it can't guard.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan ExposedUntil;

    [DataField, AutoNetworkedField]
    public float ExposedBonus;

    /// <summary>This body can't attack until then.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan AttackLockUntil;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan SlowUntil;

    [DataField, AutoNetworkedField]
    public float SlowFactor = 1f;

    /// <summary>Fell for a feint: no parry, and guarding costs double, until then.</summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan VulnerableUntil;

    /// <summary>Baits bitten recently; the second one knocks the body down.</summary>
    [DataField, AutoNetworkedField]
    public int BaitStacks;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan BaitStacksResetAt;

    /// <summary>Last speed state applied, so the movement refresh runs only on a change.</summary>
    [ViewVariables]
    public bool WasSlowed;
}

/// <summary>A weapon's attack modes, overriding the ones its damage types give it, and the one in use.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class WGMeleeModesComponent : Component
{
    /// <summary>Modes this weapon offers; empty means read them off its damage.</summary>
    [DataField]
    public List<ProtoId<WGMeleeModePrototype>> Modes = new();

    [DataField, AutoNetworkedField]
    public int Index;
}

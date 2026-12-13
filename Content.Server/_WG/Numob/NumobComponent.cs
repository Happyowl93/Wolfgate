using Content.Server.NPC.HTN;
using Content.Shared.NPC.Prototypes;
using Robust.Shared.Prototypes;
using System.Numerics;

namespace Content.Server._WG.Numob;

/// <summary>Runs numob on a mob: applies its family and traits and swaps its HTN root while the system is on.</summary>
[RegisterComponent]
public sealed partial class NumobComponent : Component
{
    /// <summary>Traits applied on top of the family's.</summary>
    [DataField]
    public List<ProtoId<MobTraitPrototype>> Traits = new();

    /// <summary>The mob's family. Null picks the highest-priority family that matches the mob.</summary>
    [DataField]
    public ProtoId<MobFamilyPrototype>? Family;

    /// <summary>The HTN root task the mob runs while numob is on.</summary>
    [DataField]
    public ProtoId<HTNCompoundPrototype> Root = "WGNumobCompound";

    /// <summary>The family whose traits are applied.</summary>
    [DataField]
    public ProtoId<MobFamilyPrototype>? ActiveFamily;

    /// <summary>Every trait applied, in the order they were merged.</summary>
    [DataField]
    public List<ProtoId<MobTraitPrototype>> ActiveTraits = new();

    /// <summary>Whether the traits' components are on the mob.</summary>
    [DataField]
    public bool TraitsApplied;

    /// <summary>
    /// Names of the components the traits added because the mob lacked them, removed with the traits.
    /// </summary>
    [DataField]
    public List<string> AddedComponents = new();

    /// <summary>
    /// Names of the prototype components the traits overrode, put back from the prototype with the traits.
    /// </summary>
    [DataField]
    public List<string> ReplacedComponents = new();

    /// <summary>
    /// Factions the family's relations put in the mob's own friendly list, taken out with the traits.
    /// </summary>
    [DataField]
    public List<ProtoId<NpcFactionPrototype>> RelationFriendly = new();

    /// <summary>Factions the family's relations put in the mob's own hostile list, taken out with the traits.</summary>
    [DataField]
    public List<ProtoId<NpcFactionPrototype>> RelationHostile = new();

    /// <summary>Whether the traits set the blackboard's NavInteract, so removing them restores it.</summary>
    [DataField]
    public bool NavInteractSet;

    /// <summary>The blackboard's own NavInteract before the traits set it. Null when the key was unset.</summary>
    [DataField]
    public bool? OriginalNavInteract;

    /// <summary>What the damage the mob takes is divided by, from its difficulty.</summary>
    [ViewVariables]
    public float Toughness = 1f;

    /// <summary>Whether the mob is alive and active, and so counted in <c>NumobSystem.Count</c>.</summary>
    [ViewVariables]
    public bool Live;

    /// <summary>The HTN root the mob had before numob, restored when numob turns off. Null while off.</summary>
    [DataField]
    public string? OriginalRoot;

    /// <summary>The blackboard vision radius before numob, restored when numob turns off.</summary>
    [DataField]
    public float? OriginalVision;

    /// <summary>The blackboard aggro vision radius before numob, restored when numob turns off.</summary>
    [DataField]
    public float? OriginalAggroVision;

    /// <summary>Ring buffer of the mob's latest decisions.</summary>
    [ViewVariables]
    public MobDecision[] Log = new MobDecision[16];

    /// <summary>The <see cref="Log"/> slot the next decision goes in.</summary>
    [ViewVariables]
    public int LogNext;

    /// <summary>How many times the mob made each kind of decision.</summary>
    [ViewVariables]
    public Dictionary<MobDecisionKind, int> Counts = new();

    /// <summary>The planning job last seen on the mob, for the plan counters.</summary>
    public HTNPlanJob? SeenJob;

    /// <summary>The plan that ran when <see cref="SeenJob"/> was first seen.</summary>
    public HTNPlan? SeenPlan;
}

/// <summary>One entry in a mob's decision log.</summary>
public record struct MobDecision(TimeSpan At, MobDecisionKind Kind, Vector2 Position, float Score)
{
    public override string ToString()
    {
        return $"{At.TotalSeconds:F1} {Kind} ({Position.X:F1}, {Position.Y:F1}) {Score:F2}";
    }
}

/// <summary>The kinds of decision a mob logs. The pick and fail entries follow the order of CoverPointMode.</summary>
public enum MobDecisionKind : byte
{
    None,
    CoverPick,
    FlankPick,
    ApproachPick,
    FirePick,
    ClearPick,
    WaitPick,
    CoverFail,
    FlankFail,
    ApproachFail,
    FireFail,
    ClearFail,
    WaitFail,
    AdvanceGranted,
    AdvanceRefused,
    NoPath,
    Lost,
    SearchJoin,
    HoldJoin,
    SearchEnd,
    OrderSuppress,
    Reload,
    StandFire,
    Backoff,
    Retreat,
    Morale,
    Patrol,
    Wary,
    Pack,
    Lurk,
    Dormant,
    Haunt,
    FriendlyHit,
    Escape,
    EscapeFail,
    ResistFire,
    Report,
    Responding,
    HiveSend,
    HiveWithdraw,
    HiveScout,
    Found,
    MeleeGuard,
    MeleeParry,
    MeleeStepBack,
    MeleeDodge,
    MeleeClash,
    MeleePunish,
    MeleeFeint,
    MeleeRest,
    HeavyHurt,
    HeavyStopped,
    HeavyWhiffed,
    HeavyDropped,
    HeavyBroken,
    HeavyLapsed,
    PullBackStay,
    PullBackReturn,
    LeaderElected,
    Aid,
}

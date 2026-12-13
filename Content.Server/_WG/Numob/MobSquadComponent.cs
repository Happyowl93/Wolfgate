using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob;

/// <summary>Groups a mob into a squad with nearby allies and shares attack slots on a hostile.</summary>
[RegisterComponent]
public sealed partial class MobSquadComponent : Component
{
    /// <summary>How many members may hold an attack slot on one hostile at once.</summary>
    [DataField]
    public int AttackSlots = 2;

    /// <summary>Seconds a member holds an attack slot, from min to max.</summary>
    [DataField]
    public float SlotMin = 4f;

    /// <summary>Most seconds a member holds an attack slot.</summary>
    [DataField]
    public float SlotMax = 7f;

    /// <summary>Seconds a member rests after its slot ends, from min to max.</summary>
    [DataField]
    public float RestMin = 2f;

    /// <summary>Most seconds a member rests after its slot ends.</summary>
    [DataField]
    public float RestMax = 4f;

    /// <summary>Melee members need a slot only within this range. Gun members fire without one in it.</summary>
    [DataField]
    public float CloseRange = 3f;

    /// <summary>Gates the mob's melee attacks with attack slots, cancelling an attack without one.</summary>
    [DataField]
    public bool Melee;

    /// <summary>A mob joins a squad of its faction on its home grid with a member this close.</summary>
    [DataField]
    public float SquadRange = 20f;

    /// <summary>Below this squad confidence the squad retreats. It stops at <see cref="RecoverAbove"/>.</summary>
    [DataField]
    public float RetreatBelow = 0.6f;

    /// <summary>Below this squad confidence, in contact, the whole squad flees.</summary>
    [DataField]
    public float RouteBelow = 0.35f;

    /// <summary>
    /// Share of living members fleeing that routs the squad, or surrendered that makes it all surrender.
    /// </summary>
    [DataField]
    public float SurrenderShare = 0.5f;

    /// <summary>Whether a retreat needs a member with a loaded ranged weapon to cover it.</summary>
    [DataField]
    public bool RetreatNeedsGuns = true;

    /// <summary>How long a calm squad takes to notice a member that died with no ally near. Zero for never.</summary>
    [DataField]
    public TimeSpan MissingDelay = TimeSpan.FromSeconds(30);

    /// <summary>Squad confidence at which a retreat ends.</summary>
    [DataField]
    public float RecoverAbove = 0.75f;

    /// <summary>Members may advance only while squad confidence is at least this.</summary>
    [DataField]
    public float AdvanceAbove = 0.5f;

    /// <summary>In a retreat, how long one half falls back while the other half covers it.</summary>
    [DataField]
    public TimeSpan SwapTime = TimeSpan.FromSeconds(3);

    /// <summary>A retreat ends once no member has seen a hostile for this long.</summary>
    [DataField]
    public TimeSpan RetreatLinger = TimeSpan.FromSeconds(8);

    /// <summary>How many members in contact flank.</summary>
    [DataField]
    public int Flankers = 1;

    /// <summary>How many members in contact give covering fire.</summary>
    [DataField]
    public int Suppressors = 1;

    /// <summary>Tiles between neighbouring members on the line.</summary>
    [DataField]
    public float LaneSpacing = 2f;

    /// <summary>A member hurt past this share of its health, or with a dry gun, rests instead of fighting.</summary>
    [DataField]
    public float RestHurt = 0.5f;

    /// <summary>A walking member keeps this far behind a squad member ahead of it.</summary>
    [DataField]
    public float FollowGap = 1.2f;

    /// <summary>Squad confidence weight for members alive against the start.</summary>
    [DataField]
    public float AliveWeight = 0.5f;

    /// <summary>Squad confidence weight for members' health.</summary>
    [DataField]
    public float HealthWeight = 0.3f;

    /// <summary>Squad confidence weight for the squad's working guns against the hostiles' guns.</summary>
    [DataField]
    public float GunWeight = 0.2f;

    /// <summary>How much of a gun a member low on ammo counts as in the squad's confidence.</summary>
    [DataField]
    public float LowAmmoGun = 0.75f;

    /// <summary>How much of a gun a member on its last rounds counts as in the squad's confidence.</summary>
    [DataField]
    public float LastAmmoGun = 0.4f;

    /// <summary>Time after a squad loses its leader before a member takes over and the leader bonus returns.</summary>
    [DataField]
    public TimeSpan Succession = TimeSpan.FromSeconds(20);

    /// <summary>Whether a squad with no leader makes its least hurt armed member one.</summary>
    [DataField]
    public bool ElectLeader = true;

    /// <summary>The trait an elected leader takes.</summary>
    [DataField]
    public ProtoId<MobTraitPrototype> LeaderTrait = "ElectedLeader";

    /// <summary>The fewest members a squad needs to elect a leader.</summary>
    [DataField]
    public int ElectMinSize = 2;

    /// <summary>Squad confidence added while a leader is alive.</summary>
    [DataField]
    public float LeaderBonus = 0.1f;

    /// <summary>Squad confidence taken off per member fleeing.</summary>
    [DataField]
    public float FleePenalty = 0.15f;

    /// <summary>ID of the mob's squad, or 0 for none.</summary>
    [ViewVariables]
    public int Squad;

    /// <summary>The member's job in its squad.</summary>
    [ViewVariables]
    public MobSquadRole Role;

    /// <summary>Where on the line the member stands, sideways from the squad's middle.</summary>
    [ViewVariables]
    public float LaneOffset;

    /// <summary>Which side a flanker goes round: 1 or -1.</summary>
    [ViewVariables]
    public int FlankSide = 1;

    /// <summary>World direction from the hostile to the squad, for the line's lanes.</summary>
    [ViewVariables]
    public System.Numerics.Vector2 LineAxis;

    /// <summary>The hostile the member holds an attack slot on, until the slot ends.</summary>
    [ViewVariables]
    public EntityUid? SlotTarget;

    /// <summary>When the member's attack slot ends.</summary>
    [ViewVariables]
    public TimeSpan SlotUntil;

    /// <summary>The member rests until this time.</summary>
    [ViewVariables]
    public TimeSpan RestUntil;
}

/// <summary>A member's job in its squad.</summary>
public enum MobSquadRole : byte
{
    None,
    Line,
    Flank,
    Suppress,
    Rest,
    FallBack,
    Cover,
}

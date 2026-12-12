namespace Content.Server._WG.Numob;

/// <summary>
/// Groups a mob into a squad with nearby allies of its group (<see cref="MobGroupKey"/>), shares attack slots on a
/// hostile and what the squad knows of hostiles, and with <see cref="Orders"/> has members take turns to advance and
/// move and order each other to give covering fire. Group-wide choices combine the members' settings; see
/// <see cref="MobSquadSystem"/>.
/// </summary>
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

    /// <summary>A mob joins a squad of its group with a member this close.</summary>
    [DataField]
    public float SquadRange = 20f;

    /// <summary>Below this squad confidence the squad retreats. It stops at <see cref="RecoverAbove"/>.</summary>
    [DataField]
    public float RetreatBelow = 0.6f;

    /// <summary>Below this squad confidence, in contact, the whole squad flees.</summary>
    [DataField]
    public float RouteBelow = 0.35f;

    /// <summary>Share of living members fleeing that routs the squad, or surrendered that makes it all surrender.</summary>
    [DataField]
    public float SurrenderShare = 0.5f;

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

    /// <summary>How many members in contact flank, and how many give covering fire.</summary>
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

    /// <summary>Squad confidence added while a leader is alive.</summary>
    [DataField]
    public float LeaderBonus = 0.1f;

    /// <summary>Squad confidence taken off per member fleeing.</summary>
    [DataField]
    public float FleePenalty = 0.15f;

    /// <summary>How long the member recalls a hostile from the squad's shared memory after a member last saw it.</summary>
    [DataField]
    public TimeSpan Memory = TimeSpan.FromSeconds(10);

    /// <summary>Takes part in squad orders: advance places, the movers limit, holding back and covering fire.</summary>
    [DataField]
    public bool Orders;

    /// <summary>For a member with no squad, allies within this range count for orders.</summary>
    [DataField]
    public float OrderRange = 8f;

    /// <summary>Time between advance checks, and between requests for covering fire.</summary>
    [DataField]
    public TimeSpan OrderInterval = TimeSpan.FromSeconds(1.5);

    /// <summary>How long an ally gives covering fire.</summary>
    [DataField]
    public TimeSpan SupportTime = TimeSpan.FromSeconds(3);

    /// <summary>How long an advance order lasts.</summary>
    [DataField]
    public TimeSpan AdvanceTime = TimeSpan.FromSeconds(6);

    /// <summary>Most allies advancing at once.</summary>
    [DataField]
    public int Advancers = 2;

    /// <summary>
    /// Most members of the mob's group after one hostile none of them can see, the mob included; the rest keep track
    /// of it but leave it be. Zero for no limit. A hostile that has hurt the mob lately is always its own to go after.
    /// </summary>
    [DataField]
    public int Hunters;

    /// <summary>Time after an order ends before the member takes another.</summary>
    [DataField]
    public TimeSpan OrderCooldown = TimeSpan.FromSeconds(6);

    /// <summary>Most allies moving at once.</summary>
    [DataField]
    public int Movers = 1;

    /// <summary>Group size, the member included, from which <see cref="LargeMovers"/> applies.</summary>
    [DataField]
    public int LargeGroup = 6;

    /// <summary>Most allies moving at once in a large group.</summary>
    [DataField]
    public int LargeMovers = 2;

    /// <summary>How long a move counts against the movers limit.</summary>
    [DataField]
    public TimeSpan MoveTime = TimeSpan.FromSeconds(4);

    /// <summary>Start of a move that counts even while the member has no speed yet.</summary>
    [DataField]
    public TimeSpan MoveGrace = TimeSpan.FromSeconds(0.6);

    /// <summary>Least seconds the member holds back for an ally.</summary>
    [DataField]
    public float WaitMin = 5f;

    /// <summary>Most seconds the member holds back for an ally.</summary>
    [DataField]
    public float WaitMax = 8f;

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

    /// <summary>The order the member follows now.</summary>
    [ViewVariables]
    public MobSquadOrderKind Order;

    /// <summary>When the current order ends.</summary>
    [ViewVariables]
    public TimeSpan OrderUntil;

    /// <summary>When the member next checks whether to advance.</summary>
    [ViewVariables]
    public TimeSpan NextAdvanceCheck;

    /// <summary>Earliest time the member takes a new order.</summary>
    [ViewVariables]
    public TimeSpan NextOrder;

    /// <summary>Earliest time the member asks for covering fire again.</summary>
    [ViewVariables]
    public TimeSpan NextRequest;

    /// <summary>Start of the member's current move.</summary>
    [ViewVariables]
    public TimeSpan MovingSince;

    /// <summary>The current move counts against the movers limit until this time.</summary>
    [ViewVariables]
    public TimeSpan MovingUntil;

    /// <summary>The member holds back for a moving ally until this time.</summary>
    [ViewVariables]
    public TimeSpan WaitingUntil;
}

/// <summary>A squad order a member follows: give covering fire or advance.</summary>
public enum MobSquadOrderKind : byte
{
    None,
    Suppress,
    Advance,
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

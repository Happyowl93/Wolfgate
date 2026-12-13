namespace Content.Server._WG.Numob;

/// <summary>Lets allies take turns to advance and move, and order each other to give covering fire.</summary>
[RegisterComponent]
public sealed partial class MobOrderComponent : Component
{
    /// <summary>For a mob with no squad, allies within this range count for orders.</summary>
    [DataField]
    public float Range = 8f;

    /// <summary>Time between advance checks, and between requests for covering fire.</summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(1.5);

    /// <summary>Tiles added to the distance of an ally low on ammo when picking who gives covering fire.</summary>
    [DataField]
    public float LowAmmoPenalty = 6f;

    /// <summary>How long an ally gives covering fire.</summary>
    [DataField]
    public TimeSpan SupportTime = TimeSpan.FromSeconds(3);

    /// <summary>How long an advance order lasts.</summary>
    [DataField]
    public TimeSpan AdvanceTime = TimeSpan.FromSeconds(6);

    /// <summary>Most allies advancing at once.</summary>
    [DataField]
    public int Advancers = 2;

    /// <summary>Time after an order ends before the mob takes another.</summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(6);

    /// <summary>Most allies moving at once.</summary>
    [DataField]
    public int Movers = 1;

    /// <summary>Group size, the mob included, from which <see cref="LargeMovers"/> applies.</summary>
    [DataField]
    public int LargeGroup = 6;

    /// <summary>Most allies moving at once in a large group.</summary>
    [DataField]
    public int LargeMovers = 2;

    /// <summary>How long a move counts against the movers limit.</summary>
    [DataField]
    public TimeSpan MoveTime = TimeSpan.FromSeconds(4);

    /// <summary>Start of a move that counts even while the mob has no speed yet.</summary>
    [DataField]
    public TimeSpan MoveGrace = TimeSpan.FromSeconds(0.6);

    /// <summary>Least seconds the mob holds back for an ally.</summary>
    [DataField]
    public float WaitMin = 5f;

    /// <summary>Most seconds the mob holds back for an ally.</summary>
    [DataField]
    public float WaitMax = 8f;

    /// <summary>The order the mob follows now.</summary>
    [ViewVariables]
    public MobOrderKind Kind;

    /// <summary>When the current order ends.</summary>
    [ViewVariables]
    public TimeSpan Until;

    /// <summary>When the mob next checks whether to advance.</summary>
    [ViewVariables]
    public TimeSpan NextCheck;

    /// <summary>Earliest time the mob takes a new order.</summary>
    [ViewVariables]
    public TimeSpan NextOrder;

    /// <summary>Earliest time the mob asks for covering fire again.</summary>
    [ViewVariables]
    public TimeSpan NextRequest;

    /// <summary>Start of the mob's current move.</summary>
    [ViewVariables]
    public TimeSpan MovingSince;

    /// <summary>The current move counts against the movers limit until this time.</summary>
    [ViewVariables]
    public TimeSpan MovingUntil;

    /// <summary>The mob holds back for a moving ally until this time.</summary>
    [ViewVariables]
    public TimeSpan WaitingUntil;
}

/// <summary>An order a mob follows: give covering fire or advance.</summary>
public enum MobOrderKind : byte
{
    None,
    Suppress,
    Advance,
}

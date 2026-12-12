using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared.Damage;
using Content.Shared.Examine;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Stealth;
using Content.Server.NPC.Systems;
using Content.Shared.NPC;


namespace Content.Server._WG.Numob;

/// <summary>
/// Tracks the hostiles each mob knows about, picks its hostile, and passes alerts between allies. Each awake numob mob
/// senses from this system's update at its own interval; everything else, HTN preconditions included, reads the
/// cached result through <see cref="Sense"/>.
/// </summary>
public sealed partial class MobSensesSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobAggroSystem _aggro = default!;
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private MobCommsSystem _comms = default!;
    [Dependency] private MobGroupSystem _groups = default!;
    [Dependency] private MobHazardSystem _hazard = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobWarySystem _wary = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedStealthSystem _stealth = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>The <see cref="MobAggroSystem"/> owner of aggro an ally's alert gave the mob.</summary>
    public const string AlertAggro = "numob-alert";

    private static readonly TimeSpan ShotWindow = TimeSpan.FromSeconds(0.5);

    private readonly HashSet<Entity<MobSensesComponent>> _listeners = new();
    private readonly HashSet<Entity<NpcFactionMemberComponent>> _nearby = new();
    private readonly HashSet<Entity<MobStateComponent>> _glanced = new();
    private readonly HashSet<Entity<MobStateComponent>> _fireLine = new();
    private readonly List<EntityUid> _hostiles = new();
    private readonly HashSet<EntityUid> _held = new();
    private readonly List<RayCastResults> _rayHits = new();
    private readonly HashSet<EntityUid> _heardShooters = new();
    private readonly Dictionary<EntityUid, int> _crowd = new();
    private readonly HashSet<EntityUid> _firstSeen = new();

    /// <summary>What advance paths planned since the last update found, applied by the update.</summary>
    private readonly List<(EntityUid Mob, EntityUid? Hostile, EntityCoordinates Target, bool Visible, bool Found)> _advancePaths = new();
    private const string TargetKey = "Target";
    private const float MovingSpeed = 0.5f;
    private const float MaxHearing = 30f;
    private const int LeadSteps = 2;
    private const float MaxAllySpeed = 6f;
    private TimeSpan _heardShootersUntil;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobSensesComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<FlyBySoundComponent, StartCollideEvent>(OnFlyBy);
        SubscribeLocalEvent<GunComponent, GunShotEvent>(OnGunShot);
        InitializePerception();
        // Senses are fresh when the NPCs plan, which happens in NPCSystem's update.
        UpdatesBefore.Add(typeof(NPCSystem));
    }

    /// <summary>Applies what planned advances found, then senses every awake numob mob whose interval is due.</summary>
    public override void Update(float frameTime)
    {
        if (!_ai.Running)
        {
            _advancePaths.Clear();
            return;
        }

        ApplyAdvancePaths();
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MobSensesComponent, ActiveNPCComponent, NumobComponent>();
        while (query.MoveNext(out var uid, out var senses, out _, out var ai))
        {
            if (ai.Live && now >= senses.NextSense)
                Refresh(uid, senses);
        }
    }

    /// <summary>
    /// Notes what an advance path planned to the mob's hostile found. Planning changes nothing: the next update logs
    /// a failure and forgets an unseen hostile it only heard or was told of, or remembers the spot of any other so
    /// the mob doesn't retry it.
    /// </summary>
    public void ReportAdvancePath(EntityUid mob, EntityUid? hostile, EntityCoordinates target, bool visible, bool found)
    {
        _advancePaths.Add((mob, hostile, target, visible, found));
    }

    private void ApplyAdvancePaths()
    {
        if (_advancePaths.Count == 0)
            return;

        var now = _timing.CurTime;
        foreach (var (mob, hostile, target, visible, found) in _advancePaths)
        {
            if (!TryComp<MobSensesComponent>(mob, out var senses))
                continue;

            if (found)
            {
                senses.NoPath = null;
                continue;
            }

            _ai.Log(mob, MobDecisionKind.NoPath, _ai.ToMap(target));
            // One the mob sensed itself, seen or struck by, is kept and tried again after the no-path memory.
            if (!visible && hostile is { } unseen && Find(senses.Known, unseen) is not { SensedAt.Ticks: > 0 })
            {
                Forget(mob, unseen);
                continue;
            }

            senses.NoPath = hostile;
            senses.NoPathPosition = target;
            senses.NoPathAt = now;
        }

        _advancePaths.Clear();
    }

    /// <summary>Whether the mob's last sense pass saw the hostile.</summary>
    public bool Sees(EntityUid uid, EntityUid hostile)
    {
        return TryComp<MobSensesComponent>(uid, out var senses) && Find(senses.Known, hostile) is { Visible: true };
    }

    /// <summary>What the mob knows of the hostile, or null when it doesn't know it.</summary>
    public MobKnownHostile? GetKnown(EntityUid uid, EntityUid hostile)
    {
        return TryComp<MobSensesComponent>(uid, out var senses) ? Find(senses.Known, hostile) : null;
    }

    /// <summary>
    /// Whether the viewer has a line of sight to the target within the range: the one sight test every numob mob,
    /// crew included, sees by. Only occluders block it, not a crate, a body or a crewmate in between.
    /// </summary>
    public bool CanSeeEntity(EntityUid viewer, EntityUid target, float range)
    {
        if (TerminatingOrDeleted(target))
            return false;

        var from = _transform.GetMapCoordinates(viewer);
        var to = _transform.GetMapCoordinates(target);
        return from.MapId == to.MapId
            && (to.Position - from.Position).LengthSquared() <= range * range
            && CanSee(from, to);
    }

    /// <summary>Makes the mob notice hostiles at once and look often until the time runs out.</summary>
    public void Brace(MobSensesComponent senses, TimeSpan until)
    {
        if (until > senses.BracedUntil)
            senses.BracedUntil = until;
    }

    /// <summary>Whether the entity is alive, conscious and hasn't surrendered, so a mob still fights it.</summary>
    public bool IsFighting(EntityUid uid)
    {
        if (!HasComp<MobStateComponent>(uid))
        {
            var live = new MobLiveTargetEvent();
            RaiseLocalEvent(uid, ref live);
            return live.Live;
        }

        return _mobState.IsAlive(uid)
            && !(TryComp<WolfmedConsciousnessComponent>(uid, out var consciousness)
                && consciousness.State != WolfmedConsciousness.Up)
            && !(TryComp<MobMoraleComponent>(uid, out var morale) && morale.State == MobMoraleState.Surrender);
    }

    /// <summary>The mob's senses as its last sense pass left them. Reading them changes nothing.</summary>
    public MobSensesComponent? Sense(EntityUid uid)
    {
        return CompOrNull<MobSensesComponent>(uid);
    }

    /// <summary>Marks the senses as planned on, for the visibility hold: called when a replan takes them in.</summary>
    public static void MarkPlanned(MobSensesComponent senses)
    {
        senses.Rethink = false;
        senses.PlannedVisible = senses.HostileVisible;
        senses.VisibilityChangedAt = TimeSpan.Zero;
    }

    private static void ClearHostile(MobSensesComponent senses, float vision)
    {
        senses.Rethink |= senses.Hostile != null;
        senses.Hostile = null;
        senses.HostileVisible = false;
        senses.HostileDistance = vision;
        senses.HostileWeapon = MobThreatWeapon.None;
    }

    private static MobKnownHostile? Find(List<MobKnownHostile> known, EntityUid uid)
    {
        foreach (var entry in known)
        {
            if (entry.Uid == uid)
                return entry;
        }

        return null;
    }
}

/// <summary>
/// Raised on a mob once a sense pass has worked out which known hostiles it sees, before unseen ones are dropped, so
/// another module can share those sightings or place hostiles others saw.
/// </summary>
[ByRefEvent]
public readonly record struct MobSensedHostilesEvent(List<MobKnownHostile> Known, TimeSpan Now);

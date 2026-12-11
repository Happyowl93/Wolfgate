using Content.Server.NPC.HTN;
using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Examine;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Content.Shared.Physics;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Melee;
using System.Numerics;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Shared.Physics.Components;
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
    private readonly List<RayCastResults> _rayHits = new();
    private readonly HashSet<Entity<MobHerdComponent>> _herd = new();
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
    /// a failure and forgets an unseen hostile, or remembers the spot of a seen one so the mob doesn't retry it.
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
            if (!visible && hostile is { } unseen)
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

    private void OnDamageChanged(Entity<MobSensesComponent> ent, ref DamageChangedEvent args)
    {
        if (!_ai.Running || !args.DamageIncreased)
            return;

        if (args.Origin is not { } hit)
        {
            HurtBySurroundings(ent, args.DamageDelta);
            return;
        }

        var origin = _ai.Attacker(hit);
        if (origin == ent.Owner)
        {
            HurtBySurroundings(ent, args.DamageDelta);
            return;
        }

        var damage = args.DamageDelta?.GetTotal().Float() ?? 0f;
        if (HasComp<NumobComponent>(origin) && _ai.IsAlly(ent.Owner, origin))
        {
            _ai.Log(origin, MobDecisionKind.FriendlyHit, _transform.GetMapCoordinates(ent), damage);
            Log.Info($"{ToPrettyString(origin)} hit its ally {ToPrettyString(ent)} for {damage}.");
        }

        if (_mobState.IsAlive(ent))
            RecordThreat(ent, origin, damage);

        MeleeNoise(ent, origin);
    }

    /// <summary>Marks the mob's tile as a hazard and makes it rethink, so it gets away from what hurt it.</summary>
    private void HurtBySurroundings(Entity<MobSensesComponent> ent, DamageSpecifier? delta)
    {
        if (delta == null || !_mobState.IsAlive(ent) || !TryComp<MobHazardComponent>(ent, out var hazard))
            return;

        var wasHurt = _timing.CurTime < hazard.HurtUntil;
        _hazard.RecordHurt((ent, hazard), delta);
        if (!wasHurt && _timing.CurTime < hazard.HurtUntil)
            ent.Comp.Rethink = true;
    }

    private void OnFlyBy(Entity<FlyBySoundComponent> ent, ref StartCollideEvent args)
    {
        if (!_ai.Running || args.OurFixtureId != SharedFlyBySoundSystem.FlyByFixture)
            return;

        if (!TryComp<MobSensesComponent>(args.OtherEntity, out var senses)
            || !TryComp<ProjectileComponent>(ent, out var projectile)
            || projectile.Shooter is not { } shooter
            || shooter == args.OtherEntity
            || _ai.IsAlly(args.OtherEntity, shooter))
            return;

        RecordThreat((args.OtherEntity, senses), shooter);

        var ev = new MobNearMissEvent(shooter);
        RaiseLocalEvent(args.OtherEntity, ref ev);
    }

    /// <summary>Shots at or below this sound range count as quiet.</summary>
    private const float QuietGunRange = 8f;

    private void OnGunShot(Entity<GunComponent> ent, ref GunShotEvent args)
    {
        // A suppressor swaps in a short-range sound rather than none.
        var quiet = ent.Comp.SoundGunshotModified is not { } sound || sound.Params.MaxDistance <= QuietGunRange;
        var heard = new MobGunHeardEvent(ent, args.User, quiet, args.ToCoordinates);
        RaiseLocalEvent(ref heard);
        HearGun(args.User, quiet);
    }

    private void HearGun(EntityUid user, bool quiet)
    {
        if (!_ai.Running)
            return;

        if (HasComp<NumobComponent>(user))
        {
            var fired = new MobFiredEvent();
            RaiseLocalEvent(user, ref fired);
        }

        var now = _timing.CurTime;
        if (now >= _heardShootersUntil)
        {
            _heardShooters.Clear();
            _heardShootersUntil = now + ShotWindow;
        }

        if (!HasComp<MobStateComponent>(user) || !_heardShooters.Add(user))
            return;

        Hear(_transform.GetMapCoordinates(user), user, quiet ? QuietSound : GunshotSound, !quiet);
    }

    /// <summary>Records an attacker as a threat, raises a loud alert and alerts allies.</summary>
    public void RecordThreat(Entity<MobSensesComponent> ent, EntityUid threat, float damage = 0f)
    {
        if (threat == ent.Owner || !Exists(threat) || _ai.IsAlly(ent.Owner, threat))
            return;

        var now = _timing.CurTime;
        var position = _transform.GetMapCoordinates(threat);
        var anchored = _ai.Anchor(position);
        if (HasComp<MobStateComponent>(threat))
        {
            var entry = Find(ent.Comp.Known, threat);
            if (entry == null)
            {
                entry = new MobKnownHostile { Uid = threat, Weapon = GetWeapon(threat) };
                ent.Comp.Known.Add(entry);
            }

            entry.Position = anchored;
            entry.PositionAt = now;
            entry.Damage += damage;
            if (entry.KnownUntil < now + ent.Comp.ThreatMemory)
                entry.KnownUntil = now + ent.Comp.ThreatMemory;
        }

        ent.Comp.Rethink |= ent.Comp.Threat != threat || now >= ent.Comp.ThreatUntil;
        ent.Comp.Threat = threat;
        ent.Comp.ThreatPosition = anchored;
        ent.Comp.ThreatUntil = now + ent.Comp.ThreatMemory;
        ent.Comp.LoudUntil = now + ent.Comp.LoudMemory;

        // An ally's alert gave this aggro, but the attacker now hits the mob itself, so it lasts from this hit.
        if (_aggro.Has(ent, threat, AlertAggro))
            _aggro.Claim(ent, threat, AlertAggro, ent.Comp.ThreatUntil);

        SetAlert(ent.Comp, position, now, MobAlertKind.Loud);
        AlertAllies(ent, position, HasComp<MobStateComponent>(threat) ? threat : null, now);
    }

    /// <summary>Alerts allies in range and passes on the attacker or hostile, then reports it over comms.</summary>
    private void AlertAllies(Entity<MobSensesComponent> ent, MapCoordinates position, EntityUid? aggro, TimeSpan now, EntityUid? spotted = null)
    {
        if (ent.Comp.AlertRange <= 0f || now < ent.Comp.NextAlert)
        {
            _comms.Report(ent, position, aggro, spotted, now);
            return;
        }

        ent.Comp.NextAlert = now + ent.Comp.AlertCooldown;
        var own = _transform.GetMapCoordinates(ent);
        _listeners.Clear();
        _lookup.GetEntitiesInRange(own, ent.Comp.AlertRange, _listeners);

        foreach (var ally in _listeners)
        {
            if (ally.Owner == ent.Owner
                || !_mobState.IsAlive(ally)
                || !_ai.IsAlly(ent.Owner, ally.Owner))
                continue;

            if (ent.Comp.AlertMode == MobAlertMode.Witness && !CanSee(_transform.GetMapCoordinates(ally), own))
                continue;

            Tell(ally, position, aggro, spotted, now);
        }

        _comms.Report(ent, position, aggro, spotted, now);
    }

    /// <summary>Gives an ally a contact alert at the position, the hostile seen there and aggro on the attacker.</summary>
    public void Tell(Entity<MobSensesComponent> ally, MapCoordinates position, EntityUid? aggro, EntityUid? spotted, TimeSpan now)
    {
        if (TryComp<MobWaryComponent>(ally, out var wary))
        {
            if (aggro != null)
                _wary.Startle((ally, wary), aggro, position, true, false);

            if (wary.Reaction != MobWaryReaction.Flee)
                SetAlert(ally.Comp, position, now, MobAlertKind.Contact);

            return;
        }

        SetAlert(ally.Comp, position, now, MobAlertKind.Contact);
        MarkHostile(ally, position, aggro, spotted, now);
    }

    /// <summary>
    /// Makes the hostile seen at the position known to the mob, and claims aggro on the attacker for its threat
    /// memory under <see cref="AlertAggro"/>, whatever its temperament.
    /// </summary>
    public void MarkHostile(Entity<MobSensesComponent> ent, MapCoordinates position, EntityUid? aggro, EntityUid? spotted, TimeSpan now)
    {
        if (spotted is { } seen)
        {
            var told = Find(ent.Comp.Known, seen);
            if (told == null)
            {
                told = new MobKnownHostile { Uid = seen, Weapon = GetWeapon(seen) };
                ent.Comp.Known.Add(told);
            }

            if (!told.Visible)
            {
                told.Position = _ai.Anchor(position);
                told.PositionAt = now;
            }

            if (told.KnownUntil < now + ent.Comp.ThreatMemory)
                told.KnownUntil = now + ent.Comp.ThreatMemory;
        }

        if (aggro is { } attacker)
            _aggro.Claim(ent, attacker, AlertAggro, now + ent.Comp.ThreatMemory);
    }

    /// <summary>
    /// Makes a hostile known at a point someone else saw it, as placed there at <paramref name="seenAt"/>. The mob's
    /// own sighting this pass, or a newer placing, wins; a point the mob can see empty is dropped as any other.
    /// </summary>
    public void Recall(Entity<MobSensesComponent> ent, EntityUid hostile, EntityCoordinates at, TimeSpan seenAt, TimeSpan now)
    {
        var entry = Find(ent.Comp.Known, hostile);
        if (entry == null)
        {
            entry = new MobKnownHostile { Uid = hostile, Weapon = GetWeapon(hostile) };
            ent.Comp.Known.Add(entry);
        }
        else if (entry.Visible || entry.PositionAt >= seenAt)
            return;

        entry.Position = at;
        entry.PositionAt = seenAt;
        if (entry.KnownUntil < now + ent.Comp.ThreatMemory)
            entry.KnownUntil = now + ent.Comp.ThreatMemory;
    }

    /// <summary>Whether the mob's last sense pass saw the hostile.</summary>
    public bool Sees(EntityUid uid, EntityUid hostile)
    {
        return TryComp<MobSensesComponent>(uid, out var senses) && Find(senses.Known, hostile) is { Visible: true };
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
        return _mobState.IsAlive(uid)
            && !(TryComp<WolfmedConsciousnessComponent>(uid, out var consciousness)
                && consciousness.State != WolfmedConsciousness.Up)
            && !(TryComp<MobMoraleComponent>(uid, out var morale) && morale.State == MobMoraleState.Surrender);
    }

    /// <summary>Sets the alert unless a stronger one is still running, or always when forced.</summary>
    private void SetAlert(MobSensesComponent senses, MapCoordinates position, TimeSpan now, MobAlertKind kind, bool force = false)
    {
        if (!force && now < senses.AlertUntil && kind < senses.AlertKind)
            return;

        senses.Rethink |= now >= senses.AlertUntil || kind > senses.AlertKind;
        senses.AlertPosition = _ai.Anchor(position);
        senses.AlertKind = kind;
        senses.AlertUntil = now + senses.AlertMemory;
    }

    /// <summary>Gets the mob's running alert.</summary>
    public bool TryGetAlert(EntityUid uid, out MapCoordinates position, out MobAlertKind kind)
    {
        position = MapCoordinates.Nullspace;
        kind = MobAlertKind.Quiet;
        if (!TryComp<MobSensesComponent>(uid, out var senses) || _timing.CurTime >= senses.AlertUntil)
            return false;

        position = _ai.ToMap(senses.AlertPosition);
        kind = senses.AlertKind;
        return true;
    }

    /// <summary>Gives the mob an alert at the position, loud unless another kind is given.</summary>
    public void Alert(EntityUid uid, MapCoordinates position, MobAlertKind kind = MobAlertKind.Loud)
    {
        if (TryComp<MobSensesComponent>(uid, out var senses))
            SetAlert(senses, position, _timing.CurTime, kind);
    }

    /// <summary>Sets the mob's alert kind to loud.</summary>
    public void DowngradeAlert(EntityUid uid)
    {
        if (TryComp<MobSensesComponent>(uid, out var senses))
            senses.AlertKind = MobAlertKind.Loud;
    }

    /// <summary>Ends the mob's alert.</summary>
    public void ClearAlert(EntityUid uid)
    {
        if (TryComp<MobSensesComponent>(uid, out var senses))
            senses.AlertUntil = TimeSpan.Zero;
    }

    /// <summary>Makes the mob forget the target as a known hostile, threat and current hostile.</summary>
    public void Forget(EntityUid uid, EntityUid target)
    {
        if (!TryComp<MobSensesComponent>(uid, out var senses))
            return;

        if (Find(senses.Known, target) is { } entry)
            senses.Known.Remove(entry);

        if (senses.Threat == target)
            senses.ThreatUntil = TimeSpan.Zero;

        if (senses.Hostile == target)
            ClearHostile(senses, Vision(uid));
    }

    /// <summary>Gets the average position of living allies in herd range, and the herd's cohesion.</summary>
    public bool TryGetHerdCentre(EntityUid uid, out Vector2 centre, out float cohesion)
    {
        centre = default;
        cohesion = 0f;
        if (!TryComp<MobHerdComponent>(uid, out var herd) || herd.Cohesion <= 0f)
            return false;

        var own = _transform.GetMapCoordinates(uid);
        var count = 0;
        _herd.Clear();
        _lookup.GetEntitiesInRange(own, herd.Range, _herd);
        foreach (var other in _herd)
        {
            if (other.Owner == uid || !_mobState.IsAlive(other) || !_ai.IsAlly(uid, other.Owner))
                continue;

            centre += _transform.GetMapCoordinates(other).Position;
            count++;
        }

        if (count == 0)
            return false;

        centre /= count;
        cohesion = herd.Cohesion;
        return true;
    }

    /// <summary>If a glance is due, picks an ally's recent glance, nearest visible creature or random point.</summary>
    public bool TryGlance(EntityUid uid, out MapCoordinates point, out bool follow)
    {
        point = MapCoordinates.Nullspace;
        follow = false;
        if (!TryComp<MobSensesComponent>(uid, out var senses) || senses.GlanceMax <= 0f)
            return false;

        var now = _timing.CurTime;
        if (senses.NextGlance == TimeSpan.Zero)
            senses.NextGlance = now + TimeSpan.FromSeconds(_random.NextFloat(0f, senses.GlanceMax));

        if (now < senses.NextGlance)
            return false;

        var own = _transform.GetMapCoordinates(uid);
        var nearest = senses.GlanceRange;
        _glanced.Clear();
        _lookup.GetEntitiesInRange(own, senses.GlanceRange, _glanced);
        foreach (var other in _glanced)
        {
            if (other.Owner == uid || !_mobState.IsAlive(other, other.Comp))
                continue;

            if (TryComp<MobSensesComponent>(other, out var theirs)
                && theirs.GlanceAt > TimeSpan.Zero
                && now - theirs.GlanceAt <= senses.GlanceFollow
                && _ai.ToMap(theirs.GlancePosition) is var glance
                && glance.MapId == own.MapId
                && _ai.IsAlly(uid, other.Owner))
            {
                point = glance;
                follow = true;
                return true;
            }

            var position = _transform.GetMapCoordinates(other);
            var distance = (position.Position - own.Position).Length();
            if (distance >= nearest || !CanSee(own, position))
                continue;

            nearest = distance;
            point = position;
        }

        if (point.MapId == MapId.Nullspace)
            point = new MapCoordinates(own.Position + _random.NextAngle().ToVec() * senses.GlanceRange, own.MapId);

        return true;
    }

    /// <summary>Schedules the next glance and, unless following, brings nearby allies' glances forward.</summary>
    public void StartGlance(EntityUid uid, MapCoordinates point, bool follow)
    {
        if (!TryComp<MobSensesComponent>(uid, out var senses))
            return;

        var now = _timing.CurTime;
        senses.NextGlance = now + TimeSpan.FromSeconds(_random.NextFloat(senses.GlanceMin, senses.GlanceMax));
        if (follow)
            return;

        senses.GlanceAt = now;
        senses.GlancePosition = _ai.Anchor(point);
        _listeners.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(uid), senses.AllyRange, _listeners);
        foreach (var ally in _listeners)
        {
            if (ally.Owner == uid || ally.Comp.GlanceMax <= 0f || !_ai.IsAlly(uid, ally.Owner))
                continue;

            var soon = now + TimeSpan.FromSeconds(_random.NextFloat(ally.Comp.CalloutDelayMin, ally.Comp.CalloutDelayMax));
            if (soon < ally.Comp.NextGlance)
                ally.Comp.NextGlance = soon;
        }
    }

    /// <summary>The mob's senses as its last sense pass left them. Reading them changes nothing.</summary>
    public MobSensesComponent? Sense(EntityUid uid)
    {
        return CompOrNull<MobSensesComponent>(uid);
    }

    /// <summary>
    /// Senses now: updates the mob's known hostiles, its hostile and allies, barks, alerts allies and schedules the
    /// next pass at its sense interval, or its contact interval while it has a hostile, an alert or is braced.
    /// </summary>
    public void Refresh(EntityUid uid, MobSensesComponent senses)
    {
        var now = _timing.CurTime;
        var interval = senses.Hostile != null || now < senses.AlertUntil || now < senses.BracedUntil
            ? senses.ContactSenseInterval
            : senses.SenseInterval;
        senses.NextSense = now + interval * _random.NextFloat(0.9f, 1.1f);
        _firstSeen.Clear();

        var own = _transform.GetMapCoordinates(uid);
        var vision = Vision(uid);
        var previous = senses.Hostile;
        var threat = now < senses.ThreatUntil ? senses.Threat : null;
        var known = senses.Known;

        var inverse = _transform.GetInvWorldMatrix(Transform(uid).ParentUid);
        var facing = _transform.GetWorldRotation(uid).ToWorldVec();
        var step = senses.LastSense == TimeSpan.Zero ? 0.5f : MathF.Min(1f, (float) (now - senses.LastSense).TotalSeconds);
        _noticed.Clear();
        var ownLocal = Vector2.Transform(own.Position, inverse);

        foreach (var entry in known)
        {
            entry.Visible = false;
            entry.Near = false;
        }

        _hostiles.Clear();
        _faction.GetNearbyHostiles(uid, vision, _hostiles);
        var candidates = new MobSenseHostilesEvent(_hostiles, known);
        RaiseLocalEvent(uid, ref candidates);
        foreach (var hostile in _hostiles)
        {
            if (!IsFighting(hostile))
                continue;

            var position = _transform.GetMapCoordinates(hostile);
            if (position.MapId != own.MapId)
                continue;

            var distance = (position.Position - own.Position).Length();
            if (distance > vision)
                continue;

            var visible = CanSee(own, position) && !IsStealthed(hostile, senses.StealthThreshold);
            var entry = Find(known, hostile);
            if (entry == null)
            {
                if (!visible || !Notice(uid, senses, hostile, own, position, distance, vision, facing, step, now))
                    continue;

                entry = new MobKnownHostile { Uid = hostile };
                known.Add(entry);
            }

            entry.Near = true;
            var anchored = visible || now - entry.PositionAt <= senses.Intuition ? _ai.Anchor(position) : entry.Position;
            entry.Position = anchored;

            if (!visible)
                continue;

            entry.Visible = true;
            entry.PositionAt = now;
            entry.Weapon = GetWeapon(hostile);
            if (entry.LastSeen == TimeSpan.Zero)
                _firstSeen.Add(hostile);

            entry.LastSeen = now;
            entry.SeenPosition = anchored;
            entry.Velocity = TryComp<PhysicsComponent>(hostile, out var moving)
                ? _ai.AnchorDirection(anchored, moving.LinearVelocity)
                : Vector2.Zero;
            entry.KnownUntil = now + senses.HostileMemory;

            var local = Vector2.Transform(position.Position, inverse);
            var toSelf = ownLocal - local;
            var sampled = (float) (now - entry.RushSampleAt).TotalSeconds;
            if (sampled > 0f
                && sampled <= senses.SenseInterval.TotalSeconds * 3
                && distance <= senses.RushRange
                && toSelf.Length() > 0.01f
                && Vector2.Dot(local - entry.RushSample, Vector2.Normalize(toSelf)) / sampled >= senses.RushSpeed)
            {
                if (now >= senses.RushedUntil)
                    _bark.TryBark(uid, MobBarkKind.Rushed);

                senses.RushedUntil = now + senses.RushHold;
            }

            entry.RushSample = local;
            entry.RushSampleAt = now;
        }

        var sensed = new MobSensedHostilesEvent(known, now);
        RaiseLocalEvent(uid, ref sensed);

        Forget(senses, step);
        var first = senses.LastSense == TimeSpan.Zero;
        var elapsed = (float) (now - senses.LastSense).TotalSeconds;
        senses.LastSense = now;
        MapCoordinates? lost = null;
        for (var i = known.Count - 1; i >= 0; i--)
        {
            var entry = known[i];
            var position = _ai.ToMap(entry.Position);
            entry.Distance = position.MapId == own.MapId ? (position.Position - own.Position).Length() : float.MaxValue;
            var alive = IsFighting(entry.Uid);
            var gone = entry.Uid != threat
                && (now >= entry.KnownUntil
                    || position.MapId != own.MapId
                    || !entry.Visible
                    && now - entry.PositionAt > senses.Intuition
                    && entry.Distance <= vision
                    && CanSee(own, position));

            if (!alive || gone)
            {
                if (alive && entry.Uid == previous && position.MapId == own.MapId)
                {
                    lost = position;
                    var velocity = _ai.ToWorldDirection(entry.SeenPosition, entry.Velocity);
                    senses.LostPosition = entry.Position;
                    senses.LostHeading = velocity.LengthSquared() > 0.25f
                        ? _ai.AnchorDirection(entry.Position, Vector2.Normalize(velocity))
                        : Vector2.Zero;
                    senses.LostAt = now;
                }

                known.RemoveAt(i);
                continue;
            }

            entry.Damage = MathF.Max(0f, entry.Damage - senses.DamageDecay * elapsed);
        }

        if (lost != null)
            _ai.Log(uid, MobDecisionKind.Lost, lost);

        if (lost != null)
            SetAlert(senses, lost.Value, now, now < senses.LoudUntil ? MobAlertKind.Loud : MobAlertKind.Quiet, true);

        if (previous != null && senses.GuardTime > TimeSpan.Zero)
            senses.GuardUntil = now + senses.GuardTime;

        senses.NearestAlly = null;
        senses.Hostiles = known.Count;
        senses.Guns = 0;
        var calm = known.Count == 0 && threat == null;
        if (calm && !first && now >= senses.AlertUntil)
        {
            ClearHostile(senses, vision);
            return;
        }

        senses.Allies = 0;
        var nearest = senses.AllyRange;
        _crowd.Clear();
        _nearby.Clear();
        _lookup.GetEntitiesInRange(own, senses.AllyRange, _nearby);
        foreach (var ally in _nearby)
        {
            if (ally.Owner == uid || !_mobState.IsAlive(ally) || !_ai.IsAlly(uid, ally.Owner))
                continue;

            senses.Allies++;
            if (TryComp<MobSensesComponent>(ally, out var allySenses) && allySenses.Hostile is { } theirs)
                _crowd[theirs] = _crowd.GetValueOrDefault(theirs) + 1;

            var distance = (_transform.GetMapCoordinates(ally).Position - own.Position).Length();
            if (distance > nearest)
                continue;

            nearest = distance;
            senses.NearestAlly = ally;
        }

        if (calm)
        {
            ClearHostile(senses, vision);
            return;
        }

        var hard = TryComp<MobLeashComponent>(uid, out var leash) && leash.Hard;
        MobKnownHostile? best = null;
        var aim = known.Count > 1 && GetWeapon(uid) == MobThreatWeapon.Gun ? CompOrNull<MobAimComponent>(uid) : null;
        var stuck = aim != null
            && aim.BlockedAt != TimeSpan.Zero
            && (now - aim.BlockedAt).TotalSeconds <= aim.FireLineMoveAfter
            && (now - aim.BlockedSince).TotalSeconds >= aim.FireLineMoveAfter;
        foreach (var entry in known)
        {
            entry.Score = float.MinValue;
            var position = _ai.ToMap(entry.Position);
            if (position.MapId != own.MapId)
                continue;

            if (hard && !_ai.IsInsideLeash(uid, Transform(entry.Uid).GridUid, position))
                continue;

            if (entry.Weapon == MobThreatWeapon.Gun)
                senses.Guns++;

            entry.Score = 1f - entry.Distance / MathF.Max(vision, 0.01f)
                + (entry.Visible ? senses.VisibleWeight : 0f)
                + senses.DamageWeight * MathF.Min(1f, entry.Damage / senses.DamageScale)
                - senses.CrowdWeight * _crowd.GetValueOrDefault(entry.Uid)
                + (entry.Uid == previous ? senses.StickWeight : 0f);

            if (aim != null && (entry.Uid == previous ? stuck : entry.Visible && AllyInFireLine(uid,
                    own,
                    position,
                    aim.FireLineRange,
                    aim.FireLineSpread,
                    aim.FireLineBody,
                    aim.FireLineLead,
                    aim.FireLineContact,
                    0f,
                    aim.FireLineMelee)))
                entry.Score -= senses.BlockedWeight;

            if (best == null || entry.Score > best.Score)
                best = entry;
        }

        known.Sort(static (a, b) => b.Score.CompareTo(a.Score));

        if (best == null)
        {
            ClearHostile(senses, vision);
            return;
        }

        if (best.Visible)
        {
            if (previous == null || senses.LostCalled)
                _bark.TryBark(uid, MobBarkKind.Contact);

            if (previous == null)
                senses.CalloutAt = now + TimeSpan.FromSeconds(_random.NextFloat(senses.CalloutDelayMin, senses.CalloutDelayMax));

            senses.LostCalled = false;
        }
        else if (!senses.LostCalled && best.Uid == previous && now - best.LastSeen > senses.LostGap)
        {
            senses.LostCalled = true;
            _bark.TryBark(uid, MobBarkKind.Lost);
        }

        UpdateVisibilityRethink(senses, best, previous, now);
        senses.Hostile = best.Uid;
        senses.HostilePosition = best.Position;
        senses.HostileDistance = best.Distance;
        senses.HostileVisible = best.Visible;
        senses.HostileWeapon = best.Weapon;
        if (best.LastSeen > TimeSpan.Zero)
        {
            senses.LastSeen = best.LastSeen;
            senses.LastSeenPosition = best.SeenPosition;
        }

        if (best.Uid != previous
            && TryComp<HTNComponent>(uid, out var htn)
            && htn.Blackboard.ContainsKey(TargetKey))
            htn.Blackboard.SetValue(TargetKey, best.Uid);

        if (best.Visible && now >= senses.CalloutAt)
            AlertAllies((uid, senses), _ai.ToMap(best.Position), null, now, best.Uid);

        if (senses.NoPath != null && (senses.NoPath != best.Uid || now - senses.NoPathAt > senses.NoPathMemory))
            senses.NoPath = null;
    }

    /// <summary>
    /// Asks for a replan when the hostile changes, or when it is first seen at all, at once. A flip of whether the same
    /// hostile is visible must hold for <see cref="MobSensesComponent.VisibilityHold"/> first, so one flickering in a
    /// doorway doesn't replan the mob every pass.
    /// </summary>
    private void UpdateVisibilityRethink(MobSensesComponent senses, MobKnownHostile best, EntityUid? previous, TimeSpan now)
    {
        if (best.Uid != previous || best.Visible && _firstSeen.Contains(best.Uid))
        {
            senses.Rethink = true;
            return;
        }

        if (best.Visible == senses.PlannedVisible)
        {
            senses.VisibilityChangedAt = TimeSpan.Zero;
            return;
        }

        if (senses.VisibilityChangedAt == TimeSpan.Zero)
            senses.VisibilityChangedAt = now;

        if (now - senses.VisibilityChangedAt >= senses.VisibilityHold)
            senses.Rethink = true;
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

    /// <summary>Lists the positions of known armed hostiles other than the one at the primary position.</summary>
    public void GetGunThreats(EntityUid uid, MapCoordinates primary, int max, List<MapCoordinates> into)
    {
        into.Clear();
        if (!TryComp<MobSensesComponent>(uid, out var senses))
            return;

        foreach (var entry in senses.Known)
        {
            if (into.Count >= max)
                return;

            if (entry.Weapon != MobThreatWeapon.Gun)
                continue;

            var position = _ai.ToMap(entry.Position);
            if (position.MapId != primary.MapId || (position.Position - primary.Position).Length() < 0.5f)
                continue;

            into.Add(position);
        }
    }

    /// <summary>Whether a hostile charged the mob recently, by its last sense pass.</summary>
    public bool IsRushed(EntityUid uid)
    {
        return Sense(uid) is { } senses && _timing.CurTime < senses.RushedUntil;
    }

    /// <summary>The kind of weapon the entity is or holds: gun, melee or none.</summary>
    private MobThreatWeapon GetWeapon(EntityUid uid)
    {
        if (HasComp<GunComponent>(uid))
            return MobThreatWeapon.Gun;

        var weapon = MobThreatWeapon.None;
        foreach (var held in _hands.EnumerateHeld(uid))
        {
            if (HasComp<GunComponent>(held))
                return MobThreatWeapon.Gun;

            if (HasComp<MeleeWeaponComponent>(held))
                weapon = MobThreatWeapon.Melee;
        }

        return weapon;
    }

    /// <summary>Whether the entity's stealth visibility is below the threshold.</summary>
    public bool IsStealthed(EntityUid uid, float threshold)
    {
        return threshold > 0f
            && TryComp<StealthComponent>(uid, out var stealth)
            && _stealth.GetVisibility(uid, stealth) < threshold;
    }

    private float Vision(EntityUid uid)
    {
        if (!TryComp<HTNComponent>(uid, out var htn))
            return 0f;

        return htn.Blackboard.GetValueOrDefault<float>(htn.Blackboard.GetVisionRadiusKey(EntityManager), EntityManager);
    }

    /// <summary>Gets the position of the mob's recent threat, else of its hostile.</summary>
    public bool TryGetThreatPosition(EntityUid uid, out MapCoordinates position)
    {
        position = MapCoordinates.Nullspace;
        if (Sense(uid) is not { } senses)
            return false;

        if (_timing.CurTime < senses.ThreatUntil)
        {
            position = Exists(senses.Threat) ? _transform.GetMapCoordinates(senses.Threat.Value) : _ai.ToMap(senses.ThreatPosition);
            return true;
        }

        position = _ai.ToMap(senses.HostilePosition);
        return senses.Hostile != null;
    }

    /// <summary>Whether any node of the path comes closer to the threat than the distance.</summary>
    public bool PathApproaches(PathResultEvent path, MapCoordinates threat, float minDistance)
    {
        foreach (var node in path.Path)
        {
            if ((_transform.ToMapCoordinates(node.Coordinates).Position - threat.Position).Length() < minDistance)
                return true;
        }

        return false;
    }

    private const float WallEdge = 0.35f;

    /// <summary>Whether an ally blocks a shot, with the mob's aim settings, or the defaults when it has none.</summary>
    public bool AllyInFireLine(EntityUid uid, MapCoordinates from, MapCoordinates to, MobAimComponent? aim, float bulletSpeed, float minSpread = 0f)
    {
        return aim == null
            ? AllyInFireLine(uid,
                from,
                to,
                MobAimComponent.DefaultFireLineRange,
                MathF.Max(MobAimComponent.DefaultFireLineSpread, minSpread),
                MobAimComponent.DefaultFireLineBody,
                MobAimComponent.DefaultFireLineLead,
                MobAimComponent.DefaultFireLineContact,
                bulletSpeed,
                MobAimComponent.DefaultFireLineMelee)
            : AllyInFireLine(uid,
                from,
                to,
                aim.FireLineRange,
                MathF.Max(aim.FireLineSpread, minSpread),
                aim.FireLineBody,
                aim.FireLineLead,
                aim.FireLineContact,
                bulletSpeed,
                aim.FireLineMelee);
    }

    /// <summary>Whether a living ally stands in or moves into the line of fire, and no wall shields it.</summary>
    public bool AllyInFireLine(EntityUid uid, MapCoordinates from, MapCoordinates to, float range = 0f, float spread = 0f, float body = 0f, float lead = 0f, float contact = 0f, float bulletSpeed = 0f, float melee = 0f)
    {
        var delta = to.Position - from.Position;
        var length = delta.Length();
        if (from.MapId != to.MapId || length < 0.01f)
            return false;

        var direction = delta / length;
        length = MathF.Max(length, range);
        if (body <= 0f)
            return AllyOnRay(uid, from.MapId, from.Position, direction, length);

        // A cone that widens by spread, plus each ally's movement over the lead time and bullet flight.
        var slope = MathF.Tan(MathHelper.DegreesToRadians(spread));
        var reach = MaxAllySpeed * (lead + (bulletSpeed > 0f ? length / bulletSpeed : 0f));
        var margin = MathF.Min(length, MathF.Max(body + slope * length + reach, MathF.Max(contact, melee)));
        var end = from.Position + direction * length;
        _fireLine.Clear();
        _lookup.GetEntitiesIntersecting(from.MapId, Box2.FromTwoPoints(from.Position, end).Enlarged(margin), _fireLine);
        foreach (var ally in _fireLine)
        {
            if (ally.Owner == uid || !_mobState.IsAlive(ally.Owner, ally.Comp) || !_ai.IsAlly(uid, ally.Owner))
                continue;

            var position = _transform.GetMapCoordinates(ally.Owner).Position;
            var offset = position - from.Position;
            if (offset.LengthSquared() <= contact * contact || (position - to.Position).LengthSquared() <= melee * melee)
                return true;

            var along = Vector2.Dot(offset, direction);
            var velocity = lead > 0f && TryComp<PhysicsComponent>(ally.Owner, out var physics)
                ? physics.LinearVelocity
                : Vector2.Zero;
            var flight = bulletSpeed > 0f && along > 0f ? along / bulletSpeed : 0f;
            if (along > 0f && along <= length)
            {
                var across = MathF.Abs(offset.X * direction.Y - offset.Y * direction.X);
                if (across <= body + slope * along + velocity.Length() * (lead + flight) && !WallBefore(uid, from, offset))
                    return true;
            }

            if (velocity.LengthSquared() < MovingSpeed * MovingSpeed)
                continue;

            for (var step = 0; step <= LeadSteps; step++)
            {
                var ahead = offset + velocity * (flight + lead * step / LeadSteps);
                var aheadAlong = Vector2.Dot(ahead, direction);
                if (aheadAlong > 0f
                    && aheadAlong <= length
                    && MathF.Abs(ahead.X * direction.Y - ahead.Y * direction.X) <= body + slope * aheadAlong
                    && !WallBefore(uid, from, ahead))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Whether the mob itself or a living ally stands within the radius of a point, such as a blast.</summary>
    public bool FriendlyNear(EntityUid uid, MapCoordinates point, float radius)
    {
        _fireLine.Clear();
        _lookup.GetEntitiesInRange(point, radius, _fireLine);
        foreach (var mob in _fireLine)
        {
            if (mob.Owner == uid
                || _mobState.IsAlive(mob.Owner, mob.Comp) && _ai.IsAlly(uid, mob.Owner))
                return true;
        }

        return false;
    }

    /// <summary>Whether a wall blocks both edges of the line to the offset.</summary>
    private bool WallBefore(EntityUid uid, MapCoordinates from, Vector2 offset)
    {
        var distance = offset.Length();
        if (distance < 0.01f)
            return false;

        var side = new Vector2(-offset.Y, offset.X) / distance * WallEdge;
        return WallOnRay(uid, from, offset + side) && WallOnRay(uid, from, offset - side);
    }

    /// <summary>Whether something other than a creature or an active low cover piece blocks the ray.</summary>
    private bool WallOnRay(EntityUid uid, MapCoordinates from, Vector2 offset)
    {
        var distance = offset.Length();
        var ray = new CollisionRay(from.Position, offset / distance, (int) CollisionGroup.BulletImpassable);
        foreach (var hit in _physics.IntersectRay(from.MapId, ray, distance, uid, false))
        {
            if (!HasComp<MobStateComponent>(hit.HitEntity) && !(TryComp<RequireProjectileTargetComponent>(hit.HitEntity, out var low) && low.Active))
                return true;
        }

        return false;
    }

    /// <summary>Whether the ray hits a living ally before any wall.</summary>
    private bool AllyOnRay(EntityUid uid, MapId map, Vector2 origin, Vector2 direction, float length)
    {
        var ray = new CollisionRay(origin, direction, (int) CollisionGroup.BulletImpassable);
        _rayHits.Clear();
        _rayHits.AddRange(_physics.IntersectRay(map, ray, length, uid, false));
        _rayHits.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        foreach (var hit in _rayHits)
        {
            if (TryComp<RequireProjectileTargetComponent>(hit.HitEntity, out var low) && low.Active)
                continue;

            if (!HasComp<MobStateComponent>(hit.HitEntity))
                return false;

            if (_mobState.IsAlive(hit.HitEntity) && _ai.IsAlly(uid, hit.HitEntity))
                return true;
        }

        return false;
    }

    /// <summary>Whether nothing occludes the line between the two points.</summary>
    public bool CanSee(MapCoordinates from, MapCoordinates to)
    {
        if (from.MapId != to.MapId)
            return false;

        var range = (to.Position - from.Position).Length() + 1f;
        return _examine.InRangeUnOccluded(from, to, range, null);
    }
}

/// <summary>
/// Raised on a mob once a sense pass has worked out which known hostiles it sees, before unseen ones are dropped, so
/// another module can share those sightings or place hostiles others saw.
/// </summary>
[ByRefEvent]
public readonly record struct MobSensedHostilesEvent(List<MobKnownHostile> Known, TimeSpan Now);

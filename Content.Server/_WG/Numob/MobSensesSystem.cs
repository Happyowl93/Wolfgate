using Content.Server._WG.Numob.Ship;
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

using Content.Server._WG.Remade.Director;

namespace Content.Server._WG.Numob;

/// <summary>Tracks the hostiles each mob knows about, picks its hostile, and passes alerts between allies.</summary>
public sealed partial class MobSensesSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private MobCommsSystem _comms = default!;
    [Dependency] private MobDormantSystem _dormant = default!;
    [Dependency] private MobPatrolSystem _patrol = default!;
    [Dependency] private MobHazardSystem _hazard = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MobWarySystem _wary = default!;
    [Dependency] private NpcFactionSystem _faction = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedStealthSystem _stealth = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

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
    private readonly List<EntityUid> _expiredAggro = new();
    private const string TargetKey = "Target";
    private const float MovingSpeed = 0.5f;
    private const float MaxHearing = 30f;
    private const int LeadSteps = 2;
    private const float MaxAllySpeed = 6f;
    private const int SampleGap = 3;
    private const float FirstStep = 0.5f;
    private const float SamePlace = 0.5f;
    private TimeSpan _heardShootersUntil;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobSensesComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<FlyBySoundComponent, StartCollideEvent>(OnFlyBy);
        SubscribeLocalEvent<WGGunHeardEvent>(OnGunShot);
        InitializePerception();
    }

    private void OnDamageChanged(Entity<MobSensesComponent> ent, ref DamageChangedEvent args)
    {
        if (!_ai.Enabled || !args.DamageIncreased)
            return;

        if (_ai.Tracing && args.DamageDelta != null)
        {
            EntityUid? dealer = args.Origin is { } source ? _ai.Attacker(source) : null;
            var ally = dealer is { } other
                && other != ent.Owner
                && Exists(other)
                && _faction.IsEntityFriendly(ent.Owner, other);
            _ai.TraceHurt(ent, dealer, args.DamageDelta, ally);
        }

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

        if (!Exists(origin))
            return;

        var damage = args.DamageDelta?.GetTotal().Float() ?? 0f;
        // A shot and a blow both name the attacker's body, so an attacker holding a gun is left out.
        if (hit == origin && damage > 0f && !_ai.HasGun(origin))
        {
            _ai.TallyMelee(origin, MobMeleeStat.DamageDealt, damage);
            _ai.TallyMelee(ent, MobMeleeStat.DamageTaken, damage);
        }
        if (_faction.IsEntityFriendly(ent.Owner, origin))
        {
            _ai.Record(origin, MobDecisionKind.FriendlyHit, _transform.GetMapCoordinates(ent), damage);
            Log.Debug($"{ToPrettyString(origin)} hit its ally {ToPrettyString(ent)} for {damage}.");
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
            || _faction.IsEntityFriendly(args.OtherEntity, shooter))
            return;

        RecordThreat((args.OtherEntity, senses), shooter);

        var ev = new MobNearMissEvent(shooter);
        RaiseLocalEvent(args.OtherEntity, ref ev);
    }

    private void OnGunShot(ref WGGunHeardEvent args)
    {
        if (!_ai.Running)
            return;

        if (HasComp<NumobComponent>(args.User))
        {
            var fired = new MobFiredEvent();
            RaiseLocalEvent(args.User, ref fired);
            _ai.Tally(NumobStat.Shots);
        }

        var now = _timing.CurTime;
        if (now >= _heardShootersUntil)
        {
            _heardShooters.Clear();
            _heardShootersUntil = now + ShotWindow;
        }

        if (!HasComp<MobStateComponent>(args.User) || !_heardShooters.Add(args.User))
            return;

        _wary.HeardShot(args.User);
        Hear(_transform.GetMapCoordinates(args.User), args.User, args.Quiet ? QuietSound : GunshotSound, !args.Quiet);
    }

    /// <summary>Whether the mob may treat the entity as a hostile. A ship's crewman asks his crew's rules.</summary>
    public bool Heeds(EntityUid uid, EntityUid hostile)
    {
        if (!HasComp<MobShipCrewComponent>(uid))
            return true;

        var check = new MobHostileCheckEvent(hostile);
        RaiseLocalEvent(uid, ref check);
        return check.Allowed;
    }

    /// <summary>Records an attacker as a threat, raises a loud alert and alerts allies.</summary>
    public void RecordThreat(Entity<MobSensesComponent> ent, EntityUid threat, float damage = 0f)
    {
        if (threat == ent.Owner || !Exists(threat) || _faction.IsEntityFriendly(ent.Owner, threat)
            || !Heeds(ent, threat))
            return;

        var now = _timing.CurTime;
        var position = _transform.GetMapCoordinates(threat);
        if (HasComp<MobStateComponent>(threat))
        {
            var entry = Find(ent.Comp.Known, threat);
            if (entry == null)
            {
                entry = new MobKnownHostile { Uid = threat, Weapon = GetWeapon(threat) };
                ent.Comp.Known.Add(entry);
            }

            entry.Position = position;
            entry.PositionAt = now;
            entry.Damage += damage;
            if (entry.KnownUntil < now + ent.Comp.ThreatMemory)
                entry.KnownUntil = now + ent.Comp.ThreatMemory;
        }

        ent.Comp.Rethink |= ent.Comp.Threat != threat || now >= ent.Comp.ThreatUntil;
        ent.Comp.Resting = false;
        ent.Comp.Threat = threat;
        ent.Comp.ThreatPosition = position;
        ent.Comp.ThreatUntil = now + ent.Comp.ThreatMemory;
        ent.Comp.LoudUntil = now + ent.Comp.LoudMemory;

        // An ally's alert gave this aggro, but the attacker now hits the mob itself, so it lasts from this hit.
        if (ent.Comp.AlertAggro.ContainsKey(threat))
            ent.Comp.AlertAggro[threat] = ent.Comp.ThreatUntil;

        SetAlert(ent.Comp, position, now, MobAlertKind.Loud);
        AlertAllies(ent, position, HasComp<MobStateComponent>(threat) ? threat : null, now);
    }

    /// <summary>Alerts allies in range and passes on the attacker or hostile, then reports it over comms.</summary>
    private void AlertAllies(Entity<MobSensesComponent> ent, MapCoordinates position, EntityUid? aggro, TimeSpan now,
        EntityUid? spotted = null)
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
                || !_faction.IsEntityFriendly(ent.Owner, ally.Owner))
                continue;

            if (ent.Comp.AlertMode == MobAlertMode.Witness && !CanSee(_transform.GetMapCoordinates(ally), own))
                continue;

            Tell(ally, position, aggro, spotted, now);
        }

        _comms.Report(ent, position, aggro, spotted, now);
    }

    /// <summary>
    /// Gives an ally a contact alert at the position, the hostile seen there and aggro on the attacker.
    /// </summary>
    public void Tell(Entity<MobSensesComponent> ally, MapCoordinates position, EntityUid? aggro, EntityUid? spotted,
        TimeSpan now)
    {
        if ((spotted ?? aggro) is { } subject && !Heeds(ally, subject))
            return;

        if (TryComp<MobWaryComponent>(ally, out var wary))
        {
            if (aggro != null)
                _wary.Startle((ally, wary), aggro, position, true, false);

            if (wary.Reaction != MobWaryReaction.Flee)
                SetAlert(ally.Comp, position, now, MobAlertKind.Contact);

            return;
        }

        SetAlert(ally.Comp, position, now, MobAlertKind.Contact);
        if (spotted is { } seen)
        {
            var told = Find(ally.Comp.Known, seen);
            if (told == null)
            {
                told = new MobKnownHostile { Uid = seen, Weapon = GetWeapon(seen) };
                ally.Comp.Known.Add(told);
            }

            if (!told.Visible)
            {
                told.Position = position;
                told.PositionAt = now;
            }

            if (told.KnownUntil < now + ally.Comp.ThreatMemory)
                told.KnownUntil = now + ally.Comp.ThreatMemory;
        }

        if (aggro is not { } attacker || _faction.IsEntityFriendly(ally.Owner, attacker))
            return;

        if (!ally.Comp.AlertAggro.ContainsKey(attacker))
        {
            foreach (var hostile in _faction.GetHostiles(ally.Owner))
            {
                if (hostile == attacker)
                    return;
            }

            _faction.AggroEntity(ally.Owner, attacker);
        }

        ally.Comp.AlertAggro[attacker] = now + ally.Comp.ThreatMemory;
    }

    /// <summary>Makes the mob notice hostiles at once and look often until the time runs out.</summary>
    public void Brace(MobSensesComponent senses, TimeSpan until)
    {
        if (until > senses.BracedUntil)
            senses.BracedUntil = until;
    }

    /// <summary>Drops aggro from ally alerts that has run out.</summary>
    private void ForgetAggro(EntityUid uid, MobSensesComponent senses, TimeSpan now)
    {
        _expiredAggro.Clear();
        foreach (var (attacker, until) in senses.AlertAggro)
        {
            if (now >= until)
                _expiredAggro.Add(attacker);
        }

        foreach (var attacker in _expiredAggro)
        {
            senses.AlertAggro.Remove(attacker);
            _faction.DeAggroEntity(uid, attacker);
        }
    }

    /// <summary>
    /// Whether the entity is alive and conscious, so a mob still fights it. One that has surrendered counts only
    /// when the mob does not spare those.
    /// </summary>
    public bool IsFighting(EntityUid uid, bool spare = true)
    {
        return _mobState.IsAlive(uid)
            && !(TryComp<WolfmedConsciousnessComponent>(uid, out var consciousness)
                && consciousness.State != WolfmedConsciousness.Up)
            && !(spare && TryComp<MobMoraleComponent>(uid, out var morale) && morale.State == MobMoraleState.Surrender);
    }

    /// <summary>Whether the mob leaves a hostile that has surrendered alone.</summary>
    public bool SparesSurrendered(EntityUid uid)
    {
        return !TryComp<MobSensesComponent>(uid, out var senses) || senses.SparesSurrendered;
    }

    /// <summary>Drops every aggro an ally's alert gave the mob.</summary>
    public void ClearAggro(EntityUid uid)
    {
        if (!TryComp<MobSensesComponent>(uid, out var senses))
            return;

        foreach (var attacker in senses.AlertAggro.Keys)
        {
            _faction.DeAggroEntity(uid, attacker);
        }

        senses.AlertAggro.Clear();
    }

    /// <summary>Makes the mob tense for its tense time, so it notices a hostile sooner.</summary>
    public void SetTense(EntityUid uid)
    {
        if (TryComp<MobSensesComponent>(uid, out var senses))
            senses.TenseUntil = _timing.CurTime + senses.TenseTime;
    }

    /// <summary>Sets the alert unless a stronger one is still running, or always when forced.</summary>
    private static void SetAlert(MobSensesComponent senses, MapCoordinates position, TimeSpan now, MobAlertKind kind,
        bool force = false)
    {
        if (!force && now < senses.AlertUntil && kind < senses.AlertKind)
            return;

        senses.Rethink |= now >= senses.AlertUntil || kind > senses.AlertKind;
        senses.AlertPosition = position;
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

        position = senses.AlertPosition;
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
            if (other.Owner == uid || !_mobState.IsAlive(other) || !_faction.IsEntityFriendly(uid, other.Owner))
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

    /// <summary>
    /// Gets the average direction the herd members in range are moving in, and how many of them move.
    /// </summary>
    public bool TryGetHerdHeading(EntityUid uid, out Vector2 heading, out float movingShare)
    {
        heading = default;
        movingShare = 0f;
        if (!TryComp<MobHerdComponent>(uid, out var herd))
            return false;

        var count = 0;
        var moving = 0;
        _herd.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(uid), herd.Range, _herd);
        foreach (var other in _herd)
        {
            if (other.Owner == uid || !_mobState.IsAlive(other) || !_faction.IsEntityFriendly(uid, other.Owner))
                continue;

            count++;
            if (!TryComp<PhysicsComponent>(other, out var body)
                || body.LinearVelocity.LengthSquared() < MovingSpeed * MovingSpeed)
                continue;

            moving++;
            heading += Vector2.Normalize(body.LinearVelocity);
        }

        if (moving == 0)
            return false;

        movingShare = (float) moving / count;
        heading = heading.LengthSquared() > 0.01f ? Vector2.Normalize(heading) : Vector2.Zero;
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
                && theirs.GlancePosition.MapId == own.MapId
                && _faction.IsEntityFriendly(uid, other.Owner))
            {
                point = theirs.GlancePosition;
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
        senses.GlancePosition = point;
        _listeners.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(uid), senses.AllyRange, _listeners);
        foreach (var ally in _listeners)
        {
            if (ally.Owner == uid || ally.Comp.GlanceMax <= 0f || !_faction.IsEntityFriendly(uid, ally.Owner))
                continue;

            var soon = now + TimeSpan.FromSeconds(_random.NextFloat(ally.Comp.CalloutDelayMin,
                ally.Comp.CalloutDelayMax));
            if (soon < ally.Comp.NextGlance)
                ally.Comp.NextGlance = soon;
        }
    }

    /// <summary>Returns the mob's senses, updating hostiles and allies when its interval is due.</summary>
    public MobSensesComponent? Sense(EntityUid uid)
    {
        if (!TryComp<MobSensesComponent>(uid, out var senses))
            return null;

        var now = _timing.CurTime;
        if (now < senses.NextSense)
            return senses;

        var interval = senses.Hostile != null || now < senses.AlertUntil || now < senses.BracedUntil
            ? senses.ContactSenseInterval
            : senses.SenseInterval;
        senses.NextSense = now + interval * _random.NextFloat(0.9f, 1.1f);
        var wasVisible = senses.HostileVisible;

        var own = _transform.GetMapCoordinates(uid);
        if (senses.Resting && senses.RestWakeAt != TimeSpan.Zero && now >= senses.RestWakeAt)
        {
            senses.Resting = false;
            SetAlert(senses, senses.RestWakeOrigin, now, MobAlertKind.Loud, true);
        }

        var vision = senses.Resting ? 0f : Vision(uid);
        var previous = senses.Hostile;
        var threat = now < senses.ThreatUntil ? senses.Threat : null;
        var known = senses.Known;
        if (senses.AlertAggro.Count > 0)
            ForgetAggro(uid, senses, now);

        var inverse = _transform.GetInvWorldMatrix(Transform(uid).ParentUid);
        var facing = _transform.GetWorldRotation(uid).ToWorldVec();
        var step = senses.LastSense == TimeSpan.Zero
            ? FirstStep
            : MathF.Min(1f, (float) (now - senses.LastSense).TotalSeconds);
        _noticed.Clear();
        var ownLocal = Vector2.Transform(own.Position, inverse);

        foreach (var entry in known)
        {
            entry.Visible = false;
            entry.Near = false;
        }

        _hostiles.Clear();
        _faction.GetNearbyHostiles(uid, vision, _hostiles);
        var crewman = HasComp<MobShipCrewComponent>(uid);
        TryComp<MobWaryComponent>(uid, out var warner);
        foreach (var hostile in _hostiles)
        {
            if (!IsFighting(hostile, senses.SparesSurrendered))
                continue;

            if (warner != null && _wary.HoldsOff(warner, hostile))
                continue;

            if (crewman && !Heeds(uid, hostile))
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
            if (visible || now - entry.PositionAt <= senses.Intuition)
                entry.Position = position;

            if (!visible)
                continue;

            entry.Visible = true;
            entry.PositionAt = now;
            entry.Weapon = GetWeapon(hostile);
            entry.LastSeen = now;
            entry.SeenPosition = position;
            entry.Velocity = TryComp<PhysicsComponent>(hostile, out var moving) ? moving.LinearVelocity : Vector2.Zero;
            entry.KnownUntil = now + senses.HostileMemory;

            var local = Vector2.Transform(position.Position, inverse);
            var toSelf = ownLocal - local;
            var sampled = (float) (now - entry.RushSampleAt).TotalSeconds;
            if (sampled > 0f
                && sampled <= senses.SenseInterval.TotalSeconds * SampleGap
                && distance <= senses.RushRange
                && toSelf.Length() > 0.01f
                && Vector2.Dot(local - entry.RushSample, Vector2.Normalize(toSelf)) / sampled >= senses.RushSpeed)
            {
                if (now >= senses.RushedUntil)
                    _bark.TryBark(uid, MobBarkKind.Rushed, target: hostile);

                senses.RushedUntil = now + senses.RushHold;
            }
            else if (hostile == previous
                && now >= senses.FledUntil
                && sampled > 0f
                && sampled <= senses.SenseInterval.TotalSeconds * SampleGap
                && distance >= senses.FledRange
                && toSelf.Length() > 0.01f
                && Vector2.Dot(local - entry.RushSample, Vector2.Normalize(toSelf)) / sampled <= -senses.FledSpeed)
            {
                senses.FledUntil = now + senses.FledHold;
                _bark.TryBark(uid, MobBarkKind.TargetFled, target: hostile);
            }

            entry.RushSample = local;
            entry.RushSampleAt = now;
        }

        Forget(senses, step);
        var first = senses.LastSense == TimeSpan.Zero;
        var elapsed = (float) (now - senses.LastSense).TotalSeconds;
        senses.LastSense = now;
        MapCoordinates? lost = null;
        for (var i = known.Count - 1; i >= 0; i--)
        {
            var entry = known[i];
            entry.Distance = (entry.Position.Position - own.Position).Length();
            var alive = IsFighting(entry.Uid, senses.SparesSurrendered);
            var gone = entry.Uid != threat
                && (now >= entry.KnownUntil
                    || !entry.Visible
                    && now - entry.PositionAt > senses.Intuition
                    && entry.Distance <= vision
                    && CanSee(own, entry.Position));

            if (!alive || gone)
            {
                if (alive && entry.Uid == previous)
                {
                    lost = entry.Position;
                    senses.LostHeading = entry.Velocity.LengthSquared() > MovingSpeed * MovingSpeed
                        ? Vector2.Normalize(entry.Velocity)
                        : Vector2.Zero;
                    senses.LostAt = now;
                }
                else if (!alive
                    && entry.Uid == previous
                    && Exists(entry.Uid)
                    && now - entry.LastSeen <= senses.LostGap
                    && !(TryComp<MobMoraleComponent>(entry.Uid, out var yielded)
                        && yielded.State == MobMoraleState.Surrender))
                {
                    _bark.TryBark(uid, MobBarkKind.TargetDown, target: entry.Uid);
                }

                known.RemoveAt(i);
                continue;
            }

            entry.Damage = MathF.Max(0f, entry.Damage - senses.DamageDecay * elapsed);
        }

        if (lost != null)
            _ai.Record(uid, MobDecisionKind.Lost, lost);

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
            if (now >= senses.NextFind && !senses.Resting)
                Find((uid, senses), own, vision, now);

            return senses;
        }

        senses.Allies = 0;
        var nearest = senses.AllyRange;
        _crowd.Clear();
        _nearby.Clear();
        _lookup.GetEntitiesInRange(own, senses.AllyRange, _nearby);
        foreach (var ally in _nearby)
        {
            if (ally.Owner == uid || !_faction.IsEntityFriendly(uid, ally.AsNullable()) || !_mobState.IsAlive(ally))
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
            return senses;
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
            if (entry.Position.MapId != own.MapId)
                continue;

            if (hard && !_ai.IsInsideLeash(uid, Transform(entry.Uid).GridUid, entry.Position))
                continue;

            if (entry.Weapon == MobThreatWeapon.Gun)
                senses.Guns++;

            entry.Score = 1f - entry.Distance / MathF.Max(vision, 0.01f)
                + (entry.Visible ? senses.VisibleWeight : 0f)
                + senses.DamageWeight * MathF.Min(1f, entry.Damage / senses.DamageScale)
                - senses.CrowdWeight * _crowd.GetValueOrDefault(entry.Uid)
                + (entry.Uid == previous ? senses.StickWeight : 0f)
                + entry.Weapon switch
                {
                    MobThreatWeapon.Gun => senses.ArmedWeight,
                    MobThreatWeapon.Melee => senses.ArmedWeight / 2f,
                    _ => 0f,
                };

            if (aim != null && (entry.Uid == previous ? stuck : entry.Visible && AllyInFireLine(uid,
                    own,
                    entry.Position,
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
            return senses;
        }

        if (best.Visible)
        {
            if (previous == null || senses.LostCalled)
                _bark.TryBark(uid, MobBarkKind.Contact, target: best.Uid);

            if (previous == null)
                senses.CalloutAt = now + TimeSpan.FromSeconds(_random.NextFloat(senses.CalloutDelayMin,
                    senses.CalloutDelayMax));

            senses.LostCalled = false;
        }
        else if (!senses.LostCalled
                 && best.Uid == previous
                 && now - best.LastSeen > senses.LostGap
                 && CanSee(own, best.SeenPosition))
        {
            // Lost only when the mob looks at where the hostile was and it is gone, not when the mob is in cover.
            senses.LostCalled = true;
            senses.TenseUntil = now + senses.TenseTime;
            _bark.TryBark(uid, MobBarkKind.Lost, target: best.Uid);
        }

        senses.Rethink |= best.Uid != previous || best.Visible != wasVisible;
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
            AlertAllies((uid, senses), best.Position, null, now, best.Uid);

        if (senses.NoPath != null && (senses.NoPath != best.Uid || now - senses.NoPathAt > senses.NoPathMemory))
            senses.NoPath = null;

        return senses;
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

    /// <summary>Lists the positions of known hostiles with guns other than the one at the primary position.</summary>
    public void GetGunThreats(EntityUid uid, MapCoordinates primary, int max, List<MapCoordinates> into)
    {
        into.Clear();
        if (!TryComp<MobSensesComponent>(uid, out var senses))
            return;

        foreach (var entry in senses.Known)
        {
            if (into.Count >= max)
                return;

            if (entry.Weapon != MobThreatWeapon.Gun
                || entry.Position.MapId != primary.MapId
                || (entry.Position.Position - primary.Position).Length() < SamePlace)
                continue;

            into.Add(entry.Position);
        }
    }

    /// <summary>Whether a hostile charged the mob recently.</summary>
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
            position = Exists(senses.Threat)
                ? _transform.GetMapCoordinates(senses.Threat.Value)
                : senses.ThreatPosition;
            return true;
        }

        position = senses.HostilePosition;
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
    public bool AllyInFireLine(EntityUid uid, MapCoordinates from, MapCoordinates to, MobAimComponent? aim,
        float bulletSpeed, float minSpread = 0f)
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
    public bool AllyInFireLine(EntityUid uid, MapCoordinates from, MapCoordinates to, float range = 0f,
        float spread = 0f, float body = 0f, float lead = 0f, float contact = 0f, float bulletSpeed = 0f,
            float melee = 0f)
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
            if (ally.Owner == uid || !_mobState.IsAlive(ally.Owner, ally.Comp)
                || !_faction.IsEntityFriendly(uid, ally.Owner))
                continue;

            var position = _transform.GetMapCoordinates(ally.Owner).Position;
            var offset = position - from.Position;
            if (offset.LengthSquared() <= contact * contact
                || (position - to.Position).LengthSquared() <= melee * melee)
                return true;

            var along = Vector2.Dot(offset, direction);
            var velocity = lead > 0f && TryComp<PhysicsComponent>(ally.Owner, out var physics)
                ? physics.LinearVelocity
                : Vector2.Zero;
            var flight = bulletSpeed > 0f && along > 0f ? along / bulletSpeed : 0f;
            if (along > 0f && along <= length)
            {
                var across = MathF.Abs(offset.X * direction.Y - offset.Y * direction.X);
                if (across <= body + slope * along + velocity.Length() * (lead + flight)
                    && !WallBefore(uid, from, offset))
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
                || _mobState.IsAlive(mob.Owner, mob.Comp) && _faction.IsEntityFriendly(uid, mob.Owner))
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
        _ai.Tally(NumobStat.Rays);
        foreach (var hit in _physics.IntersectRay(from.MapId, ray, distance, uid, false))
        {
            if (!HasComp<MobStateComponent>(hit.HitEntity)
                && !(TryComp<RequireProjectileTargetComponent>(hit.HitEntity, out var low) && low.Active))
                return true;
        }

        return false;
    }

    /// <summary>Whether the ray hits a living ally before any wall.</summary>
    private bool AllyOnRay(EntityUid uid, MapId map, Vector2 origin, Vector2 direction, float length)
    {
        var ray = new CollisionRay(origin, direction, (int) CollisionGroup.BulletImpassable);
        _rayHits.Clear();
        _ai.Tally(NumobStat.Rays);
        _rayHits.AddRange(_physics.IntersectRay(map, ray, length, uid, false));
        _rayHits.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        foreach (var hit in _rayHits)
        {
            if (TryComp<RequireProjectileTargetComponent>(hit.HitEntity, out var low) && low.Active)
                continue;

            if (!HasComp<MobStateComponent>(hit.HitEntity))
                return false;

            if (_mobState.IsAlive(hit.HitEntity) && _faction.IsEntityFriendly(uid, hit.HitEntity))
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
        _ai.Tally(NumobStat.Rays);
        return _examine.InRangeUnOccluded(from, to, range, null);
    }
}

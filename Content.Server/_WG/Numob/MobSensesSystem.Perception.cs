using Robust.Server.GameObjects;
using Content.Shared.GameTicking;
using System.Linq;
using System.Numerics;
using Content.Shared.NPC.Components;
using Content.Shared._WG.Explosion;
using Content.Shared._WG.Numob;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Content.Shared.Standing;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Server._WG.Numob;

public sealed partial class MobSensesSystem
{
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private OccluderSystem _occluder = default!;

    private const float StillSpeed = 0.2f;
    private const float GunshotSound = 1.4f;
    private const float MeleeSound = 0.6f;
    private const int MaxWalls = 3;
    private const float MeleeNoiseRange = 2f;
    private const float AmbientLit = 0.25f;
    private const float QuietSound = 0.5f;
    private const float FootstepSound = 0.6f;
    private const float BlastSound = 2f;
    private TimeSpan _nextSoundSweep;
    private TimeSpan _nextLitSweep;
    private const int SweepAt = 256;
    private const float OpenerRange = 1.5f;
    private const float HeardAwarenessCap = 0.99f;
    private const float ConeEdgeSight = 0.3f;
    private static readonly TimeSpan LitMemory = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SoundGap = TimeSpan.FromSeconds(0.75);

    private readonly HashSet<EntityUid> _noticed = new();
    private readonly HashSet<Entity<PointLightComponent>> _lights = new();
    private readonly List<EntityUid> _fading = new();
    private readonly HashSet<Entity<MobSensesComponent>> _hearers = new();
    private readonly HashSet<Entity<MobSensesComponent>> _watchers = new();
    private readonly Dictionary<EntityUid, (bool Lit, TimeSpan Until)> _lit = new();
    private readonly Dictionary<EntityUid, TimeSpan> _soundAt = new();
    private readonly List<EntityUid> _expired = new();
    private readonly HashSet<Entity<MobStateComponent>> _openers = new();
    private readonly List<RayCastResults> _wallHits = new();

    private void InitializePerception()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<MobFootstepEvent>(OnFootstep);
        SubscribeLocalEvent<ExplosionShockwaveEvent>(OnBlast);
        SubscribeLocalEvent<GunComponent, BoltStateChangedEvent>(OnBolt);
        SubscribeLocalEvent<GunComponent, EntInsertedIntoContainerMessage>(OnGunLoaded);
        SubscribeLocalEvent<GunComponent, OnEmptyGunShotEvent>(OnGunEmpty);
        // Hover warnings already subscribe on DoorComponent. Use the door's position for the sound.
        SubscribeLocalEvent<TransformComponent, DoorStateChangedEvent>(OnDoor);
    }

    private void OnFootstep(ref MobFootstepEvent args)
    {
        Sound(args.Uid, args.Uid, FootstepSound);
    }

    private void OnBlast(ref ExplosionShockwaveEvent args)
    {
        if (_ai.Running)
            Hear(args.Epicenter, args.Cause ?? EntityUid.Invalid, BlastSound, true);
    }

    private void OnBolt(EntityUid uid, GunComponent gun, BoltStateChangedEvent args)
    {
        Sound(uid, args.User.IsValid() ? args.User : uid, QuietSound);
    }

    private void OnGunLoaded(EntityUid uid, GunComponent gun, EntInsertedIntoContainerMessage args)
    {
        if (_ai.Running && Transform(uid).ParentUid is { Valid: true } holder && HasComp<MobStateComponent>(holder))
        {
            Sound(uid, holder, QuietSound);
            Watched(holder, MobBarkKind.TargetReloading);
        }
    }

    private void OnGunEmpty(EntityUid uid, GunComponent gun, ref OnEmptyGunShotEvent args)
    {
        if (_ai.Running && Transform(uid).ParentUid is { Valid: true } holder && HasComp<MobStateComponent>(holder))
            Watched(holder, MobBarkKind.TargetDry);
    }

    /// <summary>Has one mob that fights the entity and sees it bark about what it just did.</summary>
    private void Watched(EntityUid subject, MobBarkKind kind)
    {
        _watchers.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(subject), _hearingRange, _watchers);
        foreach (var (watcher, senses) in _watchers)
        {
            if (senses.Hostile == subject && senses.HostileVisible && _bark.TryBark(watcher, kind, target: subject))
                return;
        }
    }

    private void OnDoor(EntityUid uid, TransformComponent xform, DoorStateChangedEvent args)
    {
        if (args.State == DoorState.Opening && _ai.Running)
            Sound(uid, Opener(uid, xform), QuietSound);
    }

    /// <summary>The living mob nearest the door, taken to have opened it, else the door itself.</summary>
    private EntityUid Opener(EntityUid door, TransformComponent xform)
    {
        var at = _transform.GetMapCoordinates(door, xform);
        var opener = door;
        var nearest = OpenerRange;
        _openers.Clear();
        _lookup.GetEntitiesInRange(at, OpenerRange, _openers);
        foreach (var mob in _openers)
        {
            var distance = (_transform.GetMapCoordinates(mob).Position - at.Position).Length();
            if (distance > nearest || !_mobState.IsAlive(mob.Owner, mob.Comp))
                continue;

            nearest = distance;
            opener = mob.Owner;
        }

        return opener;
    }

    /// <summary>Makes a sound at an entity, at most one per source every 0.75 seconds.</summary>
    private void Sound(EntityUid at, EntityUid source, float loudness, bool loud = false)
    {
        if (!_ai.Running)
            return;

        var now = _timing.CurTime;
        if (_soundAt.TryGetValue(source, out var next) && now < next)
            return;

        if (_soundAt.Count >= SweepAt && now >= _nextSoundSweep)
        {
            _nextSoundSweep = now + SoundGap;
            SweepSounds(now);
        }

        _soundAt[source] = now + SoundGap;
        Hear(_transform.GetMapCoordinates(at), source, loudness, loud);
    }

    /// <summary>Drops sources whose gap is over, so the throttle never lapses for the ones still inside it.</summary>
    private void SweepSounds(TimeSpan now)
    {
        _expired.Clear();
        foreach (var (source, until) in _soundAt)
        {
            if (now >= until)
                _expired.Add(source);
        }

        foreach (var source in _expired)
        {
            _soundAt.Remove(source);
        }
    }

    /// <summary>Drops light reads whose second is over, so the ones still fresh are not worked out again.</summary>
    private void SweepLit(TimeSpan now)
    {
        _expired.Clear();
        foreach (var (uid, cached) in _lit)
        {
            if (now >= cached.Until)
                _expired.Add(uid);
        }

        foreach (var uid in _expired)
        {
            _lit.Remove(uid);
        }
    }

    /// <summary>Makes the noise of a melee fight when the blow came from close by.</summary>
    private void MeleeNoise(EntityUid victim, EntityUid attacker)
    {
        var at = _transform.GetMapCoordinates(victim);
        var from = _transform.GetMapCoordinates(attacker);
        if (at.MapId == from.MapId && (at.Position - from.Position).Length() <= MeleeNoiseRange)
            Sound(victim, attacker, MeleeSound, true);
    }

    /// <summary>
    /// Alerts unfriendly mobs in earshot of a loud sound, and raises their awareness of a quiet one's source.
    /// </summary>
    public void Hear(MapCoordinates origin, EntityUid source, float loudness, bool loud)
    {
        if (origin.MapId == MapId.Nullspace)
            return;

        var now = _timing.CurTime;
        // One upper bound per tick, including traits with unusually long hearing.
        if (_hearingSample != now)
        {
            _hearingSample = now;
            _hearingRange = 0f;
            var listeners = EntityQueryEnumerator<MobSensesComponent, ActiveNPCComponent>();
            while (listeners.MoveNext(out _, out var listenerSenses, out _))
                _hearingRange = MathF.Max(_hearingRange, listenerSenses.HearingRange);
        }

        if (_hearingRange <= 0f)
            return;

        _hearers.Clear();
        _lookup.GetEntitiesInRange(origin, _hearingRange * loudness, _hearers);
        var fight = loud && TryComp<MobSensesComponent>(source, out var fighter) && fighter.Hostile != null ? fighter : null;
        foreach (var (listener, senses) in _hearers)
        {
            // A quiet sound only matters to a mob with no hostile yet.
            if (listener == source
                || senses.HearingRange <= 0f
                || (loud ? now < senses.NextHeard : senses.Hostile != null)
                || !HasComp<ActiveNPCComponent>(listener))
                continue;

            var own = _transform.GetMapCoordinates(listener);
            var range = senses.HearingRange * loudness;
            var distance = (own.Position - origin.Position).Length();
            // The cheap checks first, so allies, such as squad mates sprinting past, cost no wall ray.
            var friendly = Exists(source) && _ai.IsAlly(listener, source);
            if (distance > range
                || !_mobState.IsAlive(listener)
                || friendly && (fight == null || !senses.HearAllies)
                // A quiet sound from a mob alerts only those hostile to it, not to neutral critters or crew.
                || !loud && HasComp<MobStateComponent>(source) && !IsHostileTo(listener, source)
                || distance > range * senses.WallHearing
                && distance > range * MathF.Pow(senses.WallHearing, Walls(own, origin)))
                continue;

            if (senses.Resting)
            {
                if (loud && loudness >= senses.RestWakeLoudness && senses.RestWakeAt == TimeSpan.Zero)
                {
                    senses.RestWakeAt = now + senses.RestWakeDelay;
                    senses.RestWakeOrigin = origin;
                }

                continue;
            }

            if (friendly)
            {
                senses.NextHeard = now + senses.AlertCooldown;
                Tell((listener, senses), _ai.ToMap(fight!.HostilePosition), null, fight.Hostile, now);
                continue;
            }

            if (loud)
            {
                _dormant.Heard(listener, loudness);
                senses.NextHeard = now + senses.AlertCooldown;
                senses.LoudUntil = now + senses.LoudMemory;
                SetAlert(listener, senses, origin, now, MobAlertKind.Loud);
                continue;
            }

            SetAlert(listener, senses, origin, now, MobAlertKind.Quiet);
            if (Exists(source) && Find(senses.Known, source) == null)
                senses.Awareness[source] = MathF.Min(HeardAwarenessCap,
                    senses.Awareness.GetValueOrDefault(source) + senses.HeardAwareness);
        }
    }

    /// <summary>Whether the listener is hostile to the source: aggro on it, or hostile to one of its factions.</summary>
    public bool IsHostileTo(EntityUid listener, EntityUid source)
    {
        if (_ai.IsAlly(listener, source) || _faction.IsIgnored(listener, source))
            return false;

        if (_faction.GetHostiles(listener).Contains(source))
            return true;

        if (!TryComp<NpcFactionMemberComponent>(source, out var member))
            return false;

        foreach (var faction in member.Factions)
        {
            if (_faction.IsFactionHostile(faction, listener))
                return true;
        }

        return false;
    }

    /// <summary>How many walls stand between two points, counted up to <see cref="MaxWalls"/>.</summary>
    private int Walls(MapCoordinates from, MapCoordinates to)
    {
        var delta = to.Position - from.Position;
        var length = delta.Length();
        if (length < 0.01f)
            return 0;

        _ai.Tally(NumobStat.Rays);
        _occluder.IntersectRay(_wallHits, from.MapId, new Ray(from.Position, delta / length), length);
        return Math.Min(_wallHits.Count, MaxWalls);
    }

    /// <summary>Adds to the mob's awareness of a hostile it can see. True once the hostile is noticed.</summary>
    private bool Notice(EntityUid uid,
        MobSensesComponent senses,
        EntityUid hostile,
        MapCoordinates own,
        MapCoordinates position,
        float distance,
        float vision,
        Vector2 facing,
        float step,
        TimeSpan now)
    {
        var score = SightScore(senses, hostile, own, position, distance, facing, now);
        if (score <= 0f)
            return false;

        if (now < senses.BracedUntil)
        {
            senses.Awareness.Remove(hostile);
            return true;
        }

        var time = MathHelper.Lerp(senses.NoticeNear, senses.NoticeFar,
            vision > 0f ? Math.Clamp(distance / vision, 0f, 1f) : 0f);
        if (now < senses.TenseUntil)
            time *= senses.TenseNotice;
        else
            time *= _memory.Notice(uid);

        var before = senses.Awareness.GetValueOrDefault(hostile);
        var value = time > 0f ? before + score * step / time : 1f;
        if (value >= 1f)
        {
            senses.Awareness.Remove(hostile);
            return true;
        }

        senses.Awareness[hostile] = value;
        _noticed.Add(hostile);
        if (before < senses.SuspectAt && value >= senses.SuspectAt)
            SetAlert(uid, senses, position, now, MobAlertKind.Quiet);

        return false;
    }

    /// <summary>How well the mob sees a hostile it has a clear line to, from 0 to about 1.3.</summary>
    private float SightScore(MobSensesComponent senses, EntityUid hostile, MapCoordinates own, MapCoordinates position,
        float distance, Vector2 facing, TimeSpan now)
    {
        var score = 1f;
        if (senses.VisionAngle > 0f && senses.VisionAngle < 360f && distance > senses.CloseRange)
        {
            var to = position.Position - own.Position;
            var half = senses.VisionAngle / 2f;
            var angle = MathF.Abs((float) Angle.ShortestDistance(facing.ToWorldAngle(), to.ToWorldAngle()).Degrees);
            if (angle > half)
                return 0f;

            var inner = half / 2f;
            if (angle > inner)
                score = MathHelper.Lerp(1f, ConeEdgeSight, (angle - inner) / (half - inner));
        }

        if (_standing.IsDown(hostile))
            score *= senses.DownFactor;

        if (TryComp<PhysicsComponent>(hostile, out var physics) && physics.LinearVelocity.Length() > StillSpeed)
        {
            if (TryComp<InputMoverComponent>(hostile, out var mover) && mover.Sprinting)
                score *= senses.SprintFactor;
        }
        else
        {
            score *= senses.StillFactor;
        }

        if (senses.DarkFactor < 1f && !IsLit(hostile, senses.LightRange, now))
            score *= senses.DarkFactor;

        return score;
    }

    /// <summary>How far the mob sees the target: the range, cut to its dark sight when the target is unlit.</summary>
    public float SightRange(MobSensesComponent senses, EntityUid target, float range, TimeSpan now)
    {
        return senses.DarkSight < 1f && !IsLit(target, senses.LightRange, now) ? range * senses.DarkSight : range;
    }

    /// <summary>Whether the map's ambient light or a nearby light shows the entity, cached for a second.</summary>
    public bool IsLit(EntityUid uid, float range, TimeSpan now)
    {
        if (_lit.TryGetValue(uid, out var cached) && now < cached.Until)
            return cached.Lit;

        if (_lit.Count >= SweepAt && now >= _nextLitSweep)
        {
            _nextLitSweep = now + LitMemory;
            SweepLit(now);
        }

        var lit = TryComp<MapLightComponent>(Transform(uid).MapUid, out var map)
                && (map.AmbientLightColor.R + map.AmbientLightColor.G + map.AmbientLightColor.B) / 3f >= AmbientLit
            || LightFalls(uid, range);
        _lit[uid] = (lit, now + LitMemory);
        return lit;
    }

    /// <summary>
    /// Whether a working light shines on the entity: one it holds or wears that is not shut away in a bag, or one
    /// within the range whose radius reaches it with nothing opaque between.
    /// </summary>
    private bool LightFalls(EntityUid uid, float range)
    {
        if (Carries(uid, CarryDepth))
            return true;

        var own = _transform.GetMapCoordinates(uid);
        _lights.Clear();
        _lookup.GetEntitiesInRange(own, range, _lights, LookupFlags.All | LookupFlags.Approximate);
        foreach (var light in _lights)
        {
            // The engine marks a light shut inside a closed container, so a lit PDA in a pocket slot that shows it
            // counts and a flashlight in a backpack does not.
            if (!light.Comp.Enabled
                || light.Comp.ContainerOccluded
                || light.Comp.Radius < 1f
                || light.Comp.Energy <= 0f)
                continue;

            if (light.Owner == uid || Transform(light).ParentUid == uid)
                return true;

            var position = _transform.GetMapCoordinates(light);
            var distance = (position.Position - own.Position).Length();
            if (position.MapId == own.MapId
                && distance <= light.Comp.Radius
                && (distance < 1f || CanSee(position, own)))
                return true;
        }

        return false;
    }

    /// <summary>How deep under the entity a carried light is looked for: its gear, then what that gear holds.</summary>
    private const int CarryDepth = 2;

    /// <summary>Whether the entity is, holds or wears a working light that nothing shuts away.</summary>
    private bool Carries(EntityUid uid, int depth)
    {
        if (TryComp<PointLightComponent>(uid, out var light)
            && light.Enabled
            && !light.ContainerOccluded
            && light.Radius >= 1f
            && light.Energy > 0f)
            return true;

        if (depth <= 0)
            return false;

        var children = Transform(uid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (Carries(child, depth - 1))
                return true;
        }

        return false;
    }

    /// <summary>Lowers awareness of every hostile that was not in sight this pass.</summary>
    private void Forget(MobSensesComponent senses, float step)
    {
        if (senses.Awareness.Count == 0)
            return;

        _fading.Clear();
        foreach (var hostile in senses.Awareness.Keys)
        {
            if (!_noticed.Contains(hostile))
                _fading.Add(hostile);
        }

        foreach (var hostile in _fading)
        {
            var value = senses.Awareness[hostile] - senses.AwarenessDecay * step;
            if (value <= 0f)
                senses.Awareness.Remove(hostile);
            else
                senses.Awareness[hostile] = value;
        }
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _hearingSample = TimeSpan.MinValue;
        _lit.Clear();
        _nextSightSweep = _nextSoundSweep = _nextLitSweep = _nextRevealSweep = TimeSpan.Zero;
        _soundAt.Clear();
        _sight.Clear();
        _revealed.Clear();
        _trackedContacts.Clear();
        _lostContacts.Clear();
        _nextContacts = TimeSpan.Zero;
        _advancePaths.Clear();
        _passSight.Clear();
        _allies.Clear();
    }
}

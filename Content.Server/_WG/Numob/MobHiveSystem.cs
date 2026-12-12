using System.Linq;
using Content.Shared.Mobs.Systems;
using Content.Shared.Mobs;
using Content.Shared.NPC;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>
/// Runs each hive as one mind: shares what any body sees, sends a capped few bodies at each hostile, holds the rest,
/// spares hurt bodies and pulls the whole hive back once it has lost too many. A hive is every body of one group
/// (<see cref="MobGroupSystem"/>). Each body is pulled back by its own <see cref="MobHiveComponent.WithdrawHurt"/>;
/// the hive-wide numbers combine the bodies' own like a squad's: the whole hive pulls back by the lowest
/// <see cref="MobHiveComponent.WithdrawShare"/> and for the longest <see cref="MobHiveComponent.RetreatTime"/>, and
/// the rest are the bodies' mean.
/// </summary>
public sealed partial class MobHiveSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobGroupSystem _registry = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan LeadTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan BraceTime = TimeSpan.FromSeconds(1);

    private readonly Dictionary<int, MobHive> _hives = new();
    private readonly HashSet<EntityUid> _joining = new();
    private readonly List<int> _empty = new();
    private readonly List<EntityUid> _gone = new();
    private readonly Dictionary<EntityUid, int> _engaged = new();
    private readonly List<(EntityUid Uid, float Distance)> _free = new();
    private int _nextHive;
    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobHiveComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<MobHiveComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<MobHiveComponent, MobGroupChangedEvent>(OnGroupChanged);
        SubscribeLocalEvent<MobHiveComponent, MobStateChangedEvent>(OnMobState);
    }

    private void OnStartup(Entity<MobHiveComponent> ent, ref ComponentStartup args)
    {
        _registry.Track(ent);
        _joining.Add(ent);
    }

    private void OnShutdown(Entity<MobHiveComponent> ent, ref ComponentShutdown args)
    {
        Leave(ent);
        _registry.Untrack(ent);
    }

    /// <summary>Moves a body whose group changed to the hive of its new group.</summary>
    private void OnGroupChanged(Entity<MobHiveComponent> ent, ref MobGroupChangedEvent args)
    {
        Leave(ent);
        _joining.Add(ent);
    }

    /// <summary>Puts a body that recovered from being downed back into a hive; the update dropped it while down.</summary>
    private void OnMobState(Entity<MobHiveComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            return;

        Leave(ent);
        _joining.Add(ent);
    }

    private void Leave(Entity<MobHiveComponent> ent)
    {
        _joining.Remove(ent);
        if (_hives.TryGetValue(ent.Comp.Hive, out var hive))
            hive.Members.Remove(ent);

        ent.Comp.Hive = 0;
        ent.Comp.SentAt = null;
        ent.Comp.ScoutUntil = TimeSpan.Zero;
        ent.Comp.Withdrawing = false;
    }

    /// <summary>Gets the hive the body belongs to.</summary>
    public bool TryGetHive(EntityUid uid, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MobHive? hive)
    {
        hive = null;
        return TryComp<MobHiveComponent>(uid, out var body) && body.Hive != 0 && _hives.TryGetValue(body.Hive, out hive);
    }

    /// <summary>Whether the hive wants this body pulled back, to spare it or because the whole hive retreats.</summary>
    public bool WantsWithdraw(EntityUid uid)
    {
        if (!TryComp<MobHiveComponent>(uid, out var body))
            return false;

        return body.Withdrawing || _hives.TryGetValue(body.Hive, out var hive) && hive.Mode == MobHiveMode.Retreat;
    }

    public override void Update(float frameTime)
    {
        if (!_ai.Running)
            return;

        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + UpdateInterval;
        foreach (var uid in _joining)
        {
            if (TryComp<MobHiveComponent>(uid, out var body) && body.Hive == 0 && _mobState.IsAlive(uid))
                Join((uid, body));
        }

        _joining.Clear();
        _empty.Clear();
        foreach (var hive in _hives.Values)
        {
            for (var i = hive.Members.Count - 1; i >= 0; i--)
            {
                var member = hive.Members[i];
                if (_mobState.IsAlive(member) && HasComp<MobHiveComponent>(member))
                    continue;

                // Cleared so the body can join again once it recovers.
                if (TryComp<MobHiveComponent>(member, out var gone))
                    gone.Hive = 0;
                hive.Members.RemoveAt(i);
            }
            if (hive.Members.Count == 0)
            {
                _empty.Add(hive.Id);
                continue;
            }

            if (hive.Members.Any(member => HasComp<ActiveNPCComponent>(member)))
                UpdateHive(hive, now);
        }

        foreach (var id in _empty)
        {
            _hives.Remove(id);
        }
    }

    /// <summary>Puts the body in the hive of its group, or starts one. A body in no group joins none.</summary>
    private void Join(Entity<MobHiveComponent> ent)
    {
        if (!_registry.TryGetKey(ent, out var key))
            return;

        MobHive? found = null;
        foreach (var hive in _hives.Values)
        {
            if (hive.Key == key)
            {
                found = hive;
                break;
            }
        }

        if (found == null)
        {
            found = new MobHive { Id = ++_nextHive, Key = key };
            _hives[found.Id] = found;
        }

        found.Members.Add(ent);
        found.Start = Math.Max(found.Start, found.Members.Count);
        ent.Comp.Hive = found.Id;
    }

    /// <summary>The hive-wide settings, combined from every body's own; see the class summary.</summary>
    private MobHiveComponent Combine(MobHive hive)
    {
        var settings = new MobHiveComponent { WithdrawShare = float.MaxValue, MaxShare = 0f, RetreatTime = TimeSpan.Zero };
        float bodies = 0f, gunBonus = 0f, maxCommitted = 0f, scouts = 0f, memory = 0f, trail = 0f;
        foreach (var member in hive.Members)
        {
            var body = Comp<MobHiveComponent>(member);
            settings.WithdrawShare = MathF.Min(settings.WithdrawShare, body.WithdrawShare);
            if (body.RetreatTime > settings.RetreatTime)
                settings.RetreatTime = body.RetreatTime;

            bodies += body.BodiesPerHostile;
            gunBonus += body.GunBonus;
            maxCommitted += body.MaxCommitted;
            scouts += body.Scouts;
            settings.MaxShare += body.MaxShare;
            memory += (float) body.Memory.TotalSeconds;
            trail += (float) body.TrailTime.TotalSeconds;
        }

        var count = Math.Max(1, hive.Members.Count);
        settings.BodiesPerHostile = (int) MathF.Round(bodies / count);
        settings.GunBonus = (int) MathF.Round(gunBonus / count);
        settings.MaxCommitted = (int) MathF.Round(maxCommitted / count);
        settings.Scouts = (int) MathF.Round(scouts / count);
        settings.MaxShare /= count;
        settings.Memory = TimeSpan.FromSeconds(memory / count);
        settings.TrailTime = TimeSpan.FromSeconds(trail / count);
        return settings;
    }

    private void UpdateHive(MobHive hive, TimeSpan now)
    {
        var settings = Combine(hive);
        Gather(hive, settings, now);

        if (hive.Mode == MobHiveMode.Hunt
            && hive.Start >= 3
            && hive.Start - hive.Members.Count >= settings.WithdrawShare * hive.Start)
        {
            hive.Mode = MobHiveMode.Retreat;
            hive.ModeUntil = now + settings.RetreatTime;
        }
        else if (hive.Mode == MobHiveMode.Retreat && now >= hive.ModeUntil)
        {
            hive.Mode = MobHiveMode.Ambush;
        }

        if (hive.Mode != MobHiveMode.Hunt)
        {
            foreach (var member in hive.Members)
            {
                var body = Comp<MobHiveComponent>(member);
                body.SentAt = null;
                body.ScoutUntil = TimeSpan.Zero;
            }

            hive.Committed = 0;
            return;
        }

        Allot(hive, settings, now);
    }

    /// <summary>Takes in what every body sees, counts bodies fighting each hostile and turns held bodies' sounds into one lead.</summary>
    private void Gather(MobHive hive, MobHiveComponent settings, TimeSpan now)
    {
        _engaged.Clear();
        foreach (var member in hive.Members)
        {
            if (!TryComp<MobSensesComponent>(member, out var senses))
                continue;

            foreach (var entry in senses.Known)
            {
                if (!entry.Visible || !entry.Position.IsValid(EntityManager))
                    continue;

                if (!hive.Known.TryGetValue(entry.Uid, out var known))
                {
                    known = new MobHiveHostile();
                    hive.Known[entry.Uid] = known;
                }

                known.Position = entry.Position;
                known.SeenAt = now;
                known.Gun = entry.Weapon == MobThreatWeapon.Gun;
            }

            if (senses.Hostile is { } hostile)
            {
                _engaged[hostile] = _engaged.GetValueOrDefault(hostile) + 1;
                continue;
            }

            var body = Comp<MobHiveComponent>(member);
            if (body.SentAt != null || now < body.ScoutUntil)
                continue;

            if (_senses.TryGetAlert(member, out var heard, out var kind) && kind != MobAlertKind.Contact)
            {
                hive.Lead = _ai.Anchor(heard);
                hive.LeadAt = now;
                _senses.ClearAlert(member);
            }
        }

        _gone.Clear();
        foreach (var (uid, known) in hive.Known)
        {
            if (now - known.SeenAt > settings.Memory || !_senses.IsFighting(uid))
                _gone.Add(uid);
        }

        foreach (var uid in _gone)
        {
            hive.Trail = hive.Known[uid].Position;
            hive.TrailUntil = now + settings.TrailTime;
            hive.TrailSent = false;
            hive.Known.Remove(uid);
        }
    }

    /// <summary>Sends capped bodies at each known hostile, spares hurt ones, sends scouts to leads and braces the rest.</summary>
    private void Allot(MobHive hive, MobHiveComponent settings, TimeSpan now)
    {
        var cap = Math.Max(1, Math.Min(settings.MaxCommitted, (int) (settings.MaxShare * hive.Members.Count)));
        var committed = 0;
        _free.Clear();

        foreach (var member in hive.Members)
        {
            var body = Comp<MobHiveComponent>(member);
            var senses = CompOrNull<MobSensesComponent>(member);
            if (body.SentAt is { } sent && !hive.Known.ContainsKey(sent))
                body.SentAt = null;

            var busy = senses?.Hostile != null || body.SentAt != null || now < body.ScoutUntil;
            if (body.Withdrawing)
            {
                if (_ai.Hurt(member) < body.WithdrawHurt - 0.15f)
                    body.Withdrawing = false;

                continue;
            }

            if (busy)
            {
                committed++;
                continue;
            }

            if (!HasComp<ActiveNPCComponent>(member)
                || _ai.Hurt(member) >= body.WithdrawHurt
                || TryComp<MobDormantComponent>(member, out var dormant) && !dormant.Awake)
                continue;

            _free.Add((member, 0f));
        }

        // A hurt body that is fighting is pulled back only when a fresh body can take its place.
        var spare = _free.Count;
        foreach (var member in hive.Members)
        {
            var body = Comp<MobHiveComponent>(member);
            if (spare == 0 || body.Withdrawing || _ai.Hurt(member) < body.WithdrawHurt)
                continue;

            if (CompOrNull<MobSensesComponent>(member)?.Hostile == null && body.SentAt == null)
                continue;

            body.Withdrawing = true;
            body.SentAt = null;
            committed--;
            spare--;
            _ai.Log(member, MobDecisionKind.HiveWithdraw, _transform.GetMapCoordinates(member));
        }

        foreach (var (hostile, known) in hive.Known)
        {
            var want = settings.BodiesPerHostile + (known.Gun ? settings.GunBonus : 0);
            var have = _engaged.GetValueOrDefault(hostile);
            foreach (var member in hive.Members)
            {
                var body = Comp<MobHiveComponent>(member);
                if (body.SentAt != hostile)
                    continue;

                if (CompOrNull<MobSensesComponent>(member)?.Hostile != hostile)
                    have++;

                Send(member, hostile, known, now);
            }

            var position = _ai.ToMap(known.Position);
            while (have < want && committed < cap && TakeNearest(position) is { } picked)
            {
                Comp<MobHiveComponent>(picked).SentAt = hostile;
                Send(picked, hostile, known, now);
                _ai.Log(picked, MobDecisionKind.HiveSend, position);
                have++;
                committed++;
            }
        }

        if (hive.Known.Count == 0)
        {
            var lead = _ai.ToMap(hive.Lead);
            if (now - hive.LeadAt <= LeadTime && lead.MapId != MapId.Nullspace && committed < cap
                && TakeNearest(lead) is { } scout)
            {
                Scout(scout, lead, now);
                hive.Lead = EntityCoordinates.Invalid;
                committed++;
            }

            var trail = _ai.ToMap(hive.Trail);
            if (!hive.TrailSent && now < hive.TrailUntil && trail.MapId != MapId.Nullspace)
            {
                hive.TrailSent = true;
                for (var i = 0; i < settings.Scouts && committed < cap && TakeNearest(trail) is { } trailScout; i++)
                {
                    Scout(trailScout, trail, now);
                    committed++;
                }
            }
        }
        else
        {
            foreach (var (member, _) in _free)
            {
                if (TryComp<MobSensesComponent>(member, out var senses))
                    _senses.Brace(senses, now + BraceTime);
            }
        }

        hive.Committed = committed;
    }

    /// <summary>Removes and returns the free body nearest the position.</summary>
    private EntityUid? TakeNearest(MapCoordinates position)
    {
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < _free.Count; i++)
        {
            var at = _transform.GetMapCoordinates(_free[i].Uid);
            if (at.MapId != position.MapId)
                continue;

            var distance = (at.Position - position.Position).LengthSquared();
            if (distance >= bestDistance)
                continue;

            best = i;
            bestDistance = distance;
        }

        if (best < 0)
            return null;

        var uid = _free[best].Uid;
        _free.RemoveAt(best);
        return uid;
    }

    /// <summary>Tells a sent body where its hostile is.</summary>
    private void Send(EntityUid uid, EntityUid hostile, MobHiveHostile known, TimeSpan now)
    {
        if (TryComp<MobSensesComponent>(uid, out var senses))
            _senses.Tell((uid, senses), _ai.ToMap(known.Position), null, hostile, now);
    }

    /// <summary>Sends a body to look at a position.</summary>
    private void Scout(EntityUid uid, MapCoordinates position, TimeSpan now)
    {
        var senses = CompOrNull<MobSensesComponent>(uid);
        Comp<MobHiveComponent>(uid).ScoutUntil = now + (senses?.AlertMemory ?? TimeSpan.FromSeconds(15));
        _senses.Alert(uid, position, MobAlertKind.Quiet);
        _ai.Log(uid, MobDecisionKind.HiveScout, position);
    }
}

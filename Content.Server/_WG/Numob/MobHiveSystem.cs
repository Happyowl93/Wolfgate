using System.Linq;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Content.Shared.NPC.Components;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>
/// Runs each hive as one mind: shares what any body sees, sends a capped few bodies at each hostile, holds the rest,
/// spares hurt bodies and pulls the whole hive back once it has lost too many.
/// </summary>
public sealed partial class MobHiveSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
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
    }

    private void OnStartup(Entity<MobHiveComponent> ent, ref ComponentStartup args)
    {
        _joining.Add(ent);
    }

    private void OnShutdown(Entity<MobHiveComponent> ent, ref ComponentShutdown args)
    {
        _joining.Remove(ent);
        if (_hives.TryGetValue(ent.Comp.Hive, out var hive))
            hive.Members.Remove(ent);
    }

    /// <summary>Gets the hive the body belongs to.</summary>
    public bool TryGetHive(EntityUid uid, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MobHive? hive)
    {
        hive = null;
        return TryComp<MobHiveComponent>(uid, out var body) && body.Hive != 0 && _hives.TryGetValue(body.Hive, out hive);
    }

    /// <summary>Moves the places the hives on a moving grid remember along with it.</summary>
    public void Carry(EntityUid grid, MobCarrySystem carry, GridPose pose)
    {
        foreach (var hive in _hives.Values)
        {
            if (hive.Grid != grid)
                continue;

            carry.Carry(ref hive.Lead, pose);
            carry.Carry(ref hive.Trail, pose);
            foreach (var hostile in hive.Known.Values)
            {
                carry.Carry(ref hostile.Position, pose);
            }
        }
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
            hive.Members.RemoveAll(member => !_mobState.IsAlive(member) || !HasComp<MobHiveComponent>(member));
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

    /// <summary>Puts the body in the hive of its faction and home grid, or starts one.</summary>
    private void Join(Entity<MobHiveComponent> ent)
    {
        if (!TryComp<NpcFactionMemberComponent>(ent, out var member) || member.Factions.Count == 0)
            return;

        var faction = member.Factions.Select(f => f.Id).Min()!;
        var grid = CompOrNull<MobLeashComponent>(ent)?.HomeGrid ?? Transform(ent).GridUid;
        MobHive? found = null;
        foreach (var hive in _hives.Values)
        {
            if (hive.Faction == faction && hive.Grid == grid)
            {
                found = hive;
                break;
            }
        }

        if (found == null)
        {
            found = new MobHive { Id = ++_nextHive, Faction = faction, Grid = grid };
            _hives[found.Id] = found;
        }

        found.Members.Add(ent);
        found.Start = Math.Max(found.Start, found.Members.Count);
        ent.Comp.Hive = found.Id;
    }

    private void UpdateHive(MobHive hive, TimeSpan now)
    {
        var settings = Comp<MobHiveComponent>(hive.Members[0]);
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
                if (!entry.Visible || entry.Position.MapId == MapId.Nullspace)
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
                hive.Lead = heard;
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
                if (_ai.Hurt(member) < settings.WithdrawHurt - 0.15f)
                    body.Withdrawing = false;

                continue;
            }

            if (busy)
            {
                committed++;
                continue;
            }

            if (!HasComp<ActiveNPCComponent>(member)
                || _ai.Hurt(member) >= settings.WithdrawHurt
                || TryComp<MobDormantComponent>(member, out var dormant) && !dormant.Awake)
                continue;

            _free.Add((member, 0f));
        }

        // A hurt body that is fighting is pulled back only when a fresh body can take its place.
        var spare = _free.Count;
        foreach (var member in hive.Members)
        {
            var body = Comp<MobHiveComponent>(member);
            if (spare == 0 || body.Withdrawing || _ai.Hurt(member) < settings.WithdrawHurt)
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

            while (have < want && committed < cap && TakeNearest(known.Position) is { } picked)
            {
                Comp<MobHiveComponent>(picked).SentAt = hostile;
                Send(picked, hostile, known, now);
                _ai.Log(picked, MobDecisionKind.HiveSend, known.Position);
                have++;
                committed++;
            }
        }

        if (hive.Known.Count == 0)
        {
            if (now - hive.LeadAt <= LeadTime && hive.Lead.MapId != MapId.Nullspace && committed < cap
                && TakeNearest(hive.Lead) is { } scout)
            {
                Scout(scout, hive.Lead, now);
                hive.Lead = MapCoordinates.Nullspace;
                committed++;
            }

            if (!hive.TrailSent && now < hive.TrailUntil && hive.Trail.MapId != MapId.Nullspace)
            {
                hive.TrailSent = true;
                for (var i = 0; i < settings.Scouts && committed < cap && TakeNearest(hive.Trail) is { } trailScout; i++)
                {
                    Scout(trailScout, hive.Trail, now);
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
            _senses.Tell((uid, senses), known.Position, null, hostile, now);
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

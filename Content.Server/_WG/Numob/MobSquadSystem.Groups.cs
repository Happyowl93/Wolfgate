using System.Numerics;
using Content.Server.NPC.Events;
using Content.Server.NPC.Systems;
using Content.Shared.NPC;
using Content.Shared.Mobs;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>One squad: mobs of one group (<see cref="MobGroupKey"/>) that stand near each other.</summary>
public sealed class MobSquadGroup
{
    /// <summary>The group's id.</summary>
    public int Id;

    /// <summary>The group every member belongs to.</summary>
    public MobGroupKey Key;

    public readonly List<EntityUid> Members = new();

    /// <summary>Hostiles a member has seen, shared with every member's senses.</summary>
    public readonly Dictionary<EntityUid, MobSquadHostile> Known = new();

    /// <summary>The most members the squad has had.</summary>
    public int Start;

    /// <summary>From 0 to 1, from members left, health, gun balance, a leader and fleeing members.</summary>
    public float Confidence = 1f;

    /// <summary>The member that leads the squad (see <see cref="MobSquadSystem.ElectLeader"/>), or null for none.</summary>
    public EntityUid? Leader;

    /// <summary>True while the squad falls back in alternating waves.</summary>
    public bool Retreating;

    /// <summary>Which half of the members in contact moves during a retreat, 0 or 1.</summary>
    public int Wave;

    /// <summary>When the retreat waves next swap.</summary>
    public TimeSpan NextSwap;

    /// <summary>When a member last sensed a hostile.</summary>
    public TimeSpan LastContact;

    /// <summary>True while the whole squad flees.</summary>
    public bool Routing;

    /// <summary>True once the squad has given up. It stays given up.</summary>
    public bool Surrendered;

    /// <summary>Where the squad's rally stands (<see cref="MobSquadRetreatMode.Rally"/>).</summary>
    public MobSquadRallyPosture Rally;

    /// <summary>The member that called the rally and keeps it going.</summary>
    public EntityUid? RallyLeader;

    /// <summary>When the rally's current posture began.</summary>
    public TimeSpan RallySince;

    /// <summary>When a rally follower last had a hostile in sight.</summary>
    public TimeSpan RallyContact;

    /// <summary>When the squad last knew of a hostile during the rally.</summary>
    public TimeSpan RallyAware;

    /// <summary>The rally point.</summary>
    public EntityCoordinates RallyPoint = EntityCoordinates.Invalid;

    /// <summary>The members that follow the rally.</summary>
    public readonly HashSet<EntityUid> Followers = new();

    /// <summary>Each follower's place at the rally point.</summary>
    public readonly Dictionary<EntityUid, EntityCoordinates> Places = new();

    /// <summary>Places nobody holds yet, for a follower who joins late.</summary>
    public readonly List<EntityCoordinates> SparePlaces = new();

    /// <summary>Losses up to here went into a rally that has ended; the next takes fresh ones.</summary>
    public TimeSpan LossesSpent;

    /// <summary>When the squad may next try to call a rally.</summary>
    public TimeSpan NextRallyCall;
}

/// <summary>A hostile a squad member has seen.</summary>
public sealed class MobSquadHostile
{
    /// <summary>Where a member last saw it.</summary>
    public EntityCoordinates Position = EntityCoordinates.Invalid;

    /// <summary>When a member last saw it.</summary>
    public TimeSpan SeenAt;
}

/// <summary>
/// The squad-wide settings, combined from every member's own each update. Retreat, rout and surrender go by the most
/// cautious member: the highest <see cref="MobSquadComponent.RetreatBelow"/>, <see cref="MobSquadComponent.RouteBelow"/>
/// and <see cref="MobSquadComponent.RecoverAbove"/>, the longest <see cref="MobSquadComponent.RetreatLinger"/> and the
/// lowest <see cref="MobSquadComponent.SurrenderShare"/>. The rest (confidence weights, swap time, flankers,
/// suppressors, lane spacing) are the members' mean. What a member does alone (slots, rest, advancing) keeps its own.
/// </summary>
public struct MobSquadSettings
{
    public float RetreatBelow;
    public float RouteBelow;
    public float RecoverAbove;
    public float SurrenderShare;
    public TimeSpan RetreatLinger;
    public TimeSpan SwapTime;
    public float AliveWeight;
    public float HealthWeight;
    public float GunWeight;
    public float LeaderBonus;
    public float FleePenalty;
    public int Flankers;
    public int Suppressors;
    public float LaneSpacing;
}

public sealed partial class MobSquadSystem
{
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private MobGroupSystem _registry = default!;
    [Dependency] private MobInventorySystem _inventory = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan GroupInterval = TimeSpan.FromSeconds(1);

    private readonly Dictionary<int, MobSquadGroup> _groups = new();

    /// <summary>
    /// When each mob of a group went down, kept per group rather than per squad so one downed before it joined a
    /// squad still counts. One who is down again is not counted twice.
    /// </summary>
    private readonly Dictionary<MobGroupKey, Dictionary<EntityUid, TimeSpan>> _fallen = new();
    private readonly HashSet<EntityUid> _joining = new();
    private readonly List<int> _emptyGroups = new();
    private readonly List<(EntityUid Uid, float Distance)> _contact = new();
    private readonly List<EntityUid> _forgotten = new();
    private int _nextGroup;
    private TimeSpan _nextGroupUpdate;

    private void InitializeGroups()
    {
        SubscribeLocalEvent<MobSquadComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<MobSquadComponent, NPCSteeringEvent>(OnSteering);
        SubscribeLocalEvent<MobSquadComponent, MobGroupChangedEvent>(OnGroupChanged);
        SubscribeLocalEvent<MobSquadComponent, MobStateChangedEvent>(OnMobState);
        SubscribeLocalEvent<MobSquadComponent, MobSenseHostilesEvent>(OnSenseHostiles);
        SubscribeLocalEvent<MobSquadComponent, MobSensedHostilesEvent>(OnSensedHostiles);
    }

    private void OnStartup(Entity<MobSquadComponent> ent, ref ComponentStartup args)
    {
        _registry.Track(ent);
        _joining.Add(ent);
    }

    /// <summary>Moves a member whose group changed, as by a new faction or post, to a squad of its new group.</summary>
    private void OnGroupChanged(Entity<MobSquadComponent> ent, ref MobGroupChangedEvent args)
    {
        Leave(ent);
        _joining.Add(ent);
    }

    /// <summary>Puts a member that recovered from being downed back into a squad; the update dropped it while down.</summary>
    private void OnMobState(Entity<MobSquadComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
        {
            if (_registry.TryGetKey(ent, out var key))
                NoteFallen(key, ent, _timing.CurTime);
            return;
        }

        Leave(ent);
        _joining.Add(ent);
    }

    /// <summary>
    /// Makes the hostiles the squad has seen known to the member, where a member last saw them, then holds those out
    /// of sight for a follower of a holding rally.
    /// </summary>
    private void OnSenseHostiles(Entity<MobSquadComponent> ent, ref MobSenseHostilesEvent args)
    {
        RecallShared(ent, ref args);
        HoldForRally(ent, ref args);
    }

    private void RecallShared(Entity<MobSquadComponent> ent, ref MobSenseHostilesEvent args)
    {
        if (!TryGetGroup(ent, out var group) || group.Known.Count == 0 || !TryComp<MobSensesComponent>(ent, out var senses))
            return;

        var now = _timing.CurTime;
        foreach (var (hostile, known) in group.Known)
        {
            if (now - known.SeenAt > ent.Comp.Memory
                || !known.Position.IsValid(EntityManager)
                || !_senses.IsFighting(hostile)
                || _ai.IsAlly(ent, hostile))
                continue;

            _senses.Recall((ent, senses), hostile, known.Position, known.SeenAt, now, held: false);
        }
    }

    /// <summary>Adds what the member sees this pass to the squad's shared memory.</summary>
    private void OnSensedHostiles(Entity<MobSquadComponent> ent, ref MobSensedHostilesEvent args)
    {
        if (!TryGetGroup(ent, out var group))
            return;

        foreach (var entry in args.Known)
        {
            if (!entry.Visible || !entry.Position.IsValid(EntityManager))
                continue;

            if (!group.Known.TryGetValue(entry.Uid, out var known))
            {
                known = new MobSquadHostile();
                group.Known[entry.Uid] = known;
            }

            known.Position = entry.Position;
            known.SeenAt = args.Now;
        }
    }

    /// <summary>Gets the squad the mob belongs to.</summary>
    public bool TryGetGroup(EntityUid uid, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MobSquadGroup? group)
    {
        group = null;
        return TryComp<MobSquadComponent>(uid, out var squad) && squad.Squad != 0 && _groups.TryGetValue(squad.Squad, out group);
    }

    /// <summary>The mob's role in its squad.</summary>
    public MobSquadRole GetRole(EntityUid uid)
    {
        return TryComp<MobSquadComponent>(uid, out var squad) ? squad.Role : MobSquadRole.None;
    }

    /// <summary>Squad confidence from 0 to 1, or one half for a mob in no squad.</summary>
    public float GetConfidence(EntityUid uid)
    {
        return TryGetGroup(uid, out var group) ? group.Confidence : 0.5f;
    }

    /// <summary>Whether the mob's squad is fleeing as a whole.</summary>
    public bool IsRouting(EntityUid uid)
    {
        return TryGetGroup(uid, out var group) && group.Routing;
    }

    /// <summary>Whether the mob's squad has surrendered as a whole.</summary>
    public bool IsSurrendered(EntityUid uid)
    {
        return TryGetGroup(uid, out var group) && group.Surrendered;
    }

    /// <summary>Whether the mob's squad lets it advance now.</summary>
    public bool AdvanceAllowed(EntityUid uid)
    {
        if (!TryComp<MobSquadComponent>(uid, out var squad) || !TryGetGroup(uid, out var group))
            return true;

        return !group.Retreating
            && squad.Role is not (MobSquadRole.Rest or MobSquadRole.FallBack)
            && group.Confidence >= squad.AdvanceAbove;
    }

    /// <summary>Whether the mob is hurt past its rest share or its gun is dry, so it sits the fight out.</summary>
    public bool NeedsRest(EntityUid uid)
    {
        var limit = CompOrNull<MobSquadComponent>(uid)?.RestHurt ?? 0.5f;
        return Hurt(uid) > limit || _inventory.IsDry(uid);
    }

    /// <summary>How close the mob is to being downed, from 0 to 1.</summary>
    private float Hurt(EntityUid uid)
    {
        return _ai.Hurt(uid);
    }

    /// <summary>Takes the mob out of its squad and drops the squad once empty.</summary>
    private void Leave(Entity<MobSquadComponent> ent)
    {
        _joining.Remove(ent);
        if (ent.Comp.Squad != 0 && _groups.TryGetValue(ent.Comp.Squad, out var group))
        {
            if (group.Leader == ent.Owner)
                Depose(group);

            group.Members.Remove(ent);
            if (group.Members.Count == 0)
                _groups.Remove(group.Id);
        }

        ent.Comp.Squad = 0;
        ent.Comp.Role = MobSquadRole.None;
    }

    /// <summary>Puts the mob in a nearby squad of its group, or starts a squad. A mob in no group joins none.</summary>
    private void Join(Entity<MobSquadComponent> ent)
    {
        if (!_registry.TryGetKey(ent, out var key))
            return;

        var position = _transform.GetMapCoordinates(ent);
        foreach (var group in _groups.Values)
        {
            if (group.Key != key || !Near(group, position, ent.Comp.SquadRange))
                continue;

            Add(group, ent);
            return;
        }

        var created = new MobSquadGroup { Id = ++_nextGroup, Key = key };
        _groups[created.Id] = created;
        Add(created, ent);
    }

    private static void Add(MobSquadGroup group, Entity<MobSquadComponent> ent)
    {
        group.Members.Add(ent);
        group.Start = Math.Max(group.Start, group.Members.Count);
        ent.Comp.Squad = group.Id;
    }

    /// <summary>
    /// Whether the squad's first member is within range of the position. Measured from one member, not any, so a
    /// squad can't chain across a whole map.
    /// </summary>
    private bool Near(MobSquadGroup group, MapCoordinates position, float range)
    {
        if (group.Members.Count == 0)
            return false;

        var at = _transform.GetMapCoordinates(group.Members[0]);
        return at.MapId == position.MapId && (at.Position - position.Position).Length() <= range;
    }

    public override void Update(float frameTime)
    {
        if (!_ai.Running)
            return;

        var now = _timing.CurTime;
        if (now < _nextGroupUpdate)
            return;

        _nextGroupUpdate = now + GroupInterval;
        foreach (var uid in _joining)
        {
            if (TryComp<MobSquadComponent>(uid, out var squad) && squad.Squad == 0 && _mobState.IsAlive(uid))
                Join((uid, squad));
        }

        _joining.Clear();
        _emptyGroups.Clear();
        foreach (var group in _groups.Values)
        {
            for (var i = group.Members.Count - 1; i >= 0; i--)
            {
                var member = group.Members[i];
                if (TryComp<MobSquadComponent>(member, out var squad) && _mobState.IsAlive(member))
                    continue;

                if (squad != null)
                {
                    squad.Squad = 0;
                    squad.Role = MobSquadRole.None;
                }

                NoteFallen(group, member, now);
                group.Members.RemoveAt(i);
            }

            Split(group);
            ElectLeader(group);
            if (group.Members.Count == 0)
            {
                _emptyGroups.Add(group.Id);
                continue;
            }

            var awake = false;
            foreach (var member in group.Members)
            {
                if (HasComp<ActiveNPCComponent>(member))
                {
                    awake = true;
                    break;
                }
            }

            if (awake)
                UpdateGroup(group, now);
        }

        foreach (var id in _emptyGroups)
        {
            _groups.Remove(id);
        }
    }

    /// <summary>
    /// Drops members that left the first member's map or strayed past twice the squad range, to join a squad where
    /// they are next update.
    /// </summary>
    private void Split(MobSquadGroup group)
    {
        if (group.Members.Count < 2)
            return;

        var lead = _transform.GetMapCoordinates(group.Members[0]);
        for (var i = group.Members.Count - 1; i >= 1; i--)
        {
            var member = group.Members[i];
            var squad = Comp<MobSquadComponent>(member);
            var at = _transform.GetMapCoordinates(member);
            if (at.MapId == lead.MapId && (at.Position - lead.Position).Length() <= squad.SquadRange * 2f)
                continue;

            if (group.Leader == member)
                Depose(group);

            group.Members.RemoveAt(i);
            squad.Squad = 0;
            squad.Role = MobSquadRole.None;
            _joining.Add(member);
        }
    }

    /// <summary>
    /// Keeps the squad's leader: a member that leads by its own <see cref="MobLeaderComponent"/>, else the one already
    /// elected while it is a living member, else, when any member elects leaders
    /// (<see cref="MobSquadComponent.ElectLeader"/>), the healthiest member, the longest in the squad on a tie. An
    /// elected leader gets a <see cref="MobLeaderComponent"/> from its own squad settings, which its squad takes back
    /// when it falls, leaves or is outranked. Its death hits its allies' morale before the next update replaces it.
    /// </summary>
    private void ElectLeader(MobSquadGroup group)
    {
        var chosen = PickLeader(group);
        if (chosen == group.Leader)
            return;

        Depose(group);
        group.Leader = chosen;
        if (chosen is not { } leader || HasComp<MobLeaderComponent>(leader))
            return;

        var squad = Comp<MobSquadComponent>(leader);
        var comp = EnsureComp<MobLeaderComponent>(leader);
        comp.Steady = squad.LeaderSteady;
        comp.DeathPenalty = squad.LeaderDeathPenalty;
        comp.Elected = true;
    }

    /// <summary>Who should lead the squad of living members now; see <see cref="ElectLeader"/>.</summary>
    private EntityUid? PickLeader(MobSquadGroup group)
    {
        var elects = false;
        EntityUid? healthiest = null;
        var best = float.MaxValue;
        foreach (var member in group.Members)
        {
            if (TryComp<MobLeaderComponent>(member, out var own) && !own.Elected)
                return member;

            elects |= Comp<MobSquadComponent>(member).ElectLeader;
            var hurt = Hurt(member);
            if (hurt < best)
            {
                best = hurt;
                healthiest = member;
            }
        }

        if (!elects)
            return null;

        return group.Leader is { } kept && group.Members.Contains(kept) && _mobState.IsAlive(kept) ? kept : healthiest;
    }

    /// <summary>Ends the squad's leadership, taking back an elected leader's <see cref="MobLeaderComponent"/>.</summary>
    private void Depose(MobSquadGroup group)
    {
        if (group.Leader is { } old
            && !TerminatingOrDeleted(old)
            && TryComp<MobLeaderComponent>(old, out var comp)
            && comp.Elected)
            RemComp(old, comp);

        group.Leader = null;
    }

    /// <summary>Starts or ends a squad rout, and makes the squad surrender once enough members have.</summary>
    private void UpdateBreak(MobSquadGroup group, in MobSquadSettings lead, TimeSpan now, bool contact,
        int fleeing, int surrendered, bool leaderSurrendered)
    {
        var count = group.Members.Count;
        if (!group.Surrendered
            && surrendered > 0
            && (leaderSurrendered || surrendered >= lead.SurrenderShare * count))
        {
            group.Surrendered = true;
            group.Routing = false;
            _bark.TryBark(group.Members[0], MobBarkKind.GroupSurrender);
            return;
        }

        if (group.Surrendered)
            return;

        if (!group.Routing
            && contact
            && (group.Confidence < lead.RouteBelow || fleeing + surrendered >= lead.SurrenderShare * count))
        {
            group.Routing = true;
            _bark.TryBark(group.Members[0], MobBarkKind.Rout);
        }
        else if (group.Routing
            && (group.Confidence >= lead.RecoverAbove || now - group.LastContact > lead.RetreatLinger))
        {
            group.Routing = false;
        }
    }

    /// <summary>Combines the members' settings into the squad's; see <see cref="MobSquadSettings"/>.</summary>
    private MobSquadSettings Combine(MobSquadGroup group, out TimeSpan memory)
    {
        var settings = new MobSquadSettings { SurrenderShare = float.MaxValue };
        float swap = 0f, flankers = 0f, suppressors = 0f;
        memory = TimeSpan.Zero;
        foreach (var member in group.Members)
        {
            var squad = Comp<MobSquadComponent>(member);
            settings.RetreatBelow = MathF.Max(settings.RetreatBelow, squad.RetreatBelow);
            settings.RouteBelow = MathF.Max(settings.RouteBelow, squad.RouteBelow);
            settings.RecoverAbove = MathF.Max(settings.RecoverAbove, squad.RecoverAbove);
            settings.SurrenderShare = MathF.Min(settings.SurrenderShare, squad.SurrenderShare);
            if (squad.RetreatLinger > settings.RetreatLinger)
                settings.RetreatLinger = squad.RetreatLinger;
            if (squad.Memory > memory)
                memory = squad.Memory;

            swap += (float) squad.SwapTime.TotalSeconds;
            settings.AliveWeight += squad.AliveWeight;
            settings.HealthWeight += squad.HealthWeight;
            settings.GunWeight += squad.GunWeight;
            settings.LeaderBonus += squad.LeaderBonus;
            settings.FleePenalty += squad.FleePenalty;
            flankers += squad.Flankers;
            suppressors += squad.Suppressors;
            settings.LaneSpacing += squad.LaneSpacing;
        }

        var count = Math.Max(1, group.Members.Count);
        settings.SwapTime = TimeSpan.FromSeconds(swap / count);
        settings.AliveWeight /= count;
        settings.HealthWeight /= count;
        settings.GunWeight /= count;
        settings.LeaderBonus /= count;
        settings.FleePenalty /= count;
        settings.Flankers = (int) MathF.Round(flankers / count);
        settings.Suppressors = (int) MathF.Round(suppressors / count);
        settings.LaneSpacing /= count;
        return settings;
    }

    /// <summary>Drops shared sightings older than the longest member memory, and hostiles no longer fighting.</summary>
    private void PruneKnown(MobSquadGroup group, TimeSpan now, TimeSpan memory)
    {
        if (group.Known.Count == 0)
            return;

        _forgotten.Clear();
        foreach (var (hostile, known) in group.Known)
        {
            if (now - known.SeenAt > memory || !_senses.IsFighting(hostile))
                _forgotten.Add(hostile);
        }

        foreach (var hostile in _forgotten)
        {
            group.Known.Remove(hostile);
        }
    }

    /// <summary>Recomputes the squad's confidence, retreat and roles from the combined settings.</summary>
    private void UpdateGroup(MobSquadGroup group, TimeSpan now)
    {
        var lead = Combine(group, out var memory);
        PruneKnown(group, now, memory);
        var hurt = 0f;
        var guns = 0;
        var hostileGuns = 0;
        var fleeing = 0;
        var surrendered = 0;
        var leaderSurrendered = false;
        var leader = group.Leader != null;
        var axis = Vector2.Zero;
        _contact.Clear();
        foreach (var member in group.Members)
        {
            hurt += Hurt(member);
            if (_ai.HasGun(member) && !_ai.HasEmptyGun(member))
                guns++;

            if (TryComp<MobMoraleComponent>(member, out var morale) && !morale.LastStand)
            {
                if (morale.State == MobMoraleState.Flee)
                    fleeing++;
                else if (morale.State == MobMoraleState.Surrender)
                {
                    surrendered++;
                    leaderSurrendered |= member == group.Leader;
                }
            }

            if (!TryComp<MobSensesComponent>(member, out var senses) || senses.Hostile == null)
                continue;

            hostileGuns = Math.Max(hostileGuns, senses.Guns);
            _contact.Add((member, senses.HostileDistance));
            var own = _transform.GetMapCoordinates(member);
            var hostileAt = _ai.ToMap(senses.HostilePosition);
            if (hostileAt.MapId == own.MapId)
                axis += own.Position - hostileAt.Position;
        }

        var count = group.Members.Count;
        var strength = guns + hostileGuns == 0 ? 1f : guns / (float) (guns + hostileGuns);
        group.Confidence = Math.Clamp(lead.AliveWeight * count / Math.Max(1, group.Start)
            + lead.HealthWeight * (1f - hurt / count)
            + lead.GunWeight * strength
            + (leader ? lead.LeaderBonus : 0f)
            - lead.FleePenalty * (fleeing + surrendered), 0f, 1f);

        var contact = _contact.Count > 0;
        if (contact)
            group.LastContact = now;

        UpdateBreak(group, lead, now, contact, fleeing, surrendered, leaderSurrendered);

        // A squad that rallies never falls back in waves; while it holds, nobody takes a role that sends it off.
        if (UpdateRally(group, lead, now, contact, out var rallyMode) && group.Rally == MobSquadRallyPosture.Hold)
        {
            group.Retreating = false;
            foreach (var member in group.Members)
            {
                Comp<MobSquadComponent>(member).Role = MobSquadRole.None;
            }

            return;
        }

        if (rallyMode)
            group.Retreating = false;
        else if (!group.Retreating && contact && count >= 2 && group.Confidence < lead.RetreatBelow)
        {
            group.Retreating = true;
            group.Wave = 0;
            group.NextSwap = now + lead.SwapTime;
            foreach (var member in group.Members)
            {
                _ai.Log(member, MobDecisionKind.Retreat, null, group.Confidence);
            }
        }
        else if (group.Retreating
            && (group.Confidence >= lead.RecoverAbove || now - group.LastContact > lead.RetreatLinger))
        {
            group.Retreating = false;
        }

        if (group.Retreating)
        {
            AssignRetreat(group, lead, now);
            return;
        }

        if (!contact)
        {
            foreach (var member in group.Members)
            {
                Comp<MobSquadComponent>(member).Role = MobSquadRole.None;
            }

            return;
        }

        axis = axis.LengthSquared() > 0.01f ? Vector2.Normalize(axis) : Vector2.UnitX;
        _contact.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        AssignRoles(group, lead, axis);
    }

    /// <summary>Falls the squad back, with members in contact in two waves that take turns to move and cover.</summary>
    private void AssignRetreat(MobSquadGroup group, in MobSquadSettings lead, TimeSpan now)
    {
        if (now >= group.NextSwap)
        {
            group.Wave = 1 - group.Wave;
            group.NextSwap = now + lead.SwapTime;
        }

        var index = 0;
        foreach (var member in group.Members)
        {
            var squad = Comp<MobSquadComponent>(member);
            var inContact = InContact(member);
            var moving = !inContact || index++ % 2 == group.Wave;
            var role = moving ? MobSquadRole.FallBack : MobSquadRole.Cover;
            if (role == MobSquadRole.Cover && squad.Role != MobSquadRole.Cover)
                Suppress(member, lead.SwapTime);

            squad.Role = role;
        }
    }

    private bool InContact(EntityUid member)
    {
        foreach (var (uid, _) in _contact)
        {
            if (uid == member)
                return true;
        }

        return false;
    }

    /// <summary>Gives members in contact, nearest first, their roles and spaces the line across the axis.</summary>
    private void AssignRoles(MobSquadGroup group, in MobSquadSettings lead, Vector2 axis)
    {
        var flankers = 0;
        var suppressors = 0;
        var line = new List<MobSquadComponent>();
        var side = 1;
        foreach (var member in group.Members)
        {
            var squad = Comp<MobSquadComponent>(member);
            if (!InContact(member))
                squad.Role = MobSquadRole.None;
        }

        for (var i = 0; i < _contact.Count; i++)
        {
            var member = _contact[i].Uid;
            var squad = Comp<MobSquadComponent>(member);
            squad.LineAxis = axis;
            if (NeedsRest(member))
            {
                squad.Role = MobSquadRole.Rest;
                continue;
            }

            var keepFlank = squad.Role == MobSquadRole.Flank && flankers < lead.Flankers;
            if (i > 0 && (keepFlank || flankers < lead.Flankers && squad.Role != MobSquadRole.Suppress))
            {
                squad.Role = MobSquadRole.Flank;
                squad.FlankSide = side;
                side = -side;
                flankers++;
                continue;
            }

            if (i > 0 && suppressors < lead.Suppressors)
            {
                squad.Role = MobSquadRole.Suppress;
                suppressors++;
                continue;
            }

            squad.Role = MobSquadRole.Line;
            line.Add(squad);
        }

        for (var i = 0; i < line.Count; i++)
        {
            line[i].LaneOffset = (i - (line.Count - 1) / 2f) * lead.LaneSpacing;
        }
    }

    /// <summary>Each squad's member positions this tick, so steering reads each member's position once a tick.</summary>
    private readonly Dictionary<MobSquadGroup, List<(EntityUid Uid, Vector2 Position)>> _steerPositions = new();

    private readonly Stack<List<(EntityUid Uid, Vector2 Position)>> _spareSteerPositions = new();

    private Robust.Shared.Timing.GameTick _steerTick;

    /// <summary>Keeps a walking member from treading on the heels of a squad member ahead of it.</summary>
    private void OnSteering(Entity<MobSquadComponent> ent, ref NPCSteeringEvent args)
    {
        var gap = ent.Comp.FollowGap;
        if (gap <= 0f || !TryGetGroup(ent, out var group) || group.Members.Count < 2)
            return;

        var gapSquared = gap * gap;
        foreach (var (other, position) in SteerPositions(group))
        {
            if (other == ent.Owner)
                continue;

            var to = position - args.WorldPosition;
            var lengthSquared = to.LengthSquared();
            if (lengthSquared <= 0.0001f || lengthSquared > gapSquared)
                continue;

            var distance = MathF.Sqrt(lengthSquared);
            var dir = args.OffsetRotation.RotateVec(to / distance);
            var weight = 1f - distance / gap;
            for (var i = 0; i < SharedNPCSteeringSystem.InterestDirections; i++)
            {
                var result = Vector2.Dot(dir, NPCSteeringSystem.Directions[i]) * weight;
                if (result > 0f)
                    args.Steering.Danger[i] = MathF.Max(args.Steering.Danger[i], result);
            }
        }
    }

    /// <summary>The squad's member positions, read once a tick: steering runs before physics moves anyone.</summary>
    private List<(EntityUid Uid, Vector2 Position)> SteerPositions(MobSquadGroup group)
    {
        if (_timing.CurTick != _steerTick)
        {
            _steerTick = _timing.CurTick;
            foreach (var list in _steerPositions.Values)
            {
                list.Clear();
                _spareSteerPositions.Push(list);
            }

            _steerPositions.Clear();
        }

        if (_steerPositions.TryGetValue(group, out var positions))
            return positions;

        positions = _spareSteerPositions.TryPop(out var spare) ? spare : new List<(EntityUid Uid, Vector2 Position)>();
        foreach (var member in group.Members)
        {
            if (!TerminatingOrDeleted(member))
                positions.Add((member, _transform.GetWorldPosition(member)));
        }

        _steerPositions[group] = positions;
        return positions;
    }
}

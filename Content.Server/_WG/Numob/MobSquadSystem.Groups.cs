using System.Linq;
using System.Numerics;
using Content.Server.NPC.Events;
using Content.Server.NPC.Systems;
using Content.Shared.Damage;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Content.Shared.NPC.Components;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>One squad: the mobs of one faction that share a home grid and stand near each other.</summary>
public sealed class MobSquadGroup
{
    /// <summary>The group's id.</summary>
    public int Id;
    /// <summary>The faction every member shares.</summary>
    public string Faction = string.Empty;
    /// <summary>The grid the group is on, or null off-grid.</summary>
    public EntityUid? Grid;

    /// <summary>The mobs in the squad.</summary>
    public readonly List<EntityUid> Members = new();

    /// <summary>The most members the squad has had.</summary>
    public int Start;

    /// <summary>From 0 to 1, from members left, health, gun balance, a leader and fleeing members.</summary>
    public float Confidence = 1f;

    /// <summary>True while the squad falls back in alternating waves.</summary>
    public bool Retreating;

    /// <summary>Which half of the members in contact moves during a retreat, 0 or 1.</summary>
    public int Wave;

    /// <summary>When the retreat waves next swap.</summary>
    public TimeSpan NextSwap;

    /// <summary>When a member last sensed a hostile.</summary>
    public TimeSpan LastContact;

    /// <summary>True once the squad has had a leader.</summary>
    public bool HadLeader;

    /// <summary>When the squad last lost its leader or acting leader, or zero while it has one.</summary>
    public TimeSpan LeaderLostAt;

    /// <summary>The member that took over after the leader was lost.</summary>
    public EntityUid? Acting;

    /// <summary>True while the whole squad flees.</summary>
    public bool Routing;

    /// <summary>True once the squad has given up. It stays given up.</summary>
    public bool Surrendered;

    /// <summary>A member that died with no ally near and has not been missed yet.</summary>
    public EntityUid? Missing;

    /// <summary>When the squad notices that member is gone.</summary>
    public TimeSpan MissingAt;
}

public sealed partial class MobSquadSystem
{
    [Dependency] private MobBarkSystem _bark = default!;
    [Dependency] private MobInventorySystem _inventory = default!;
    [Dependency] private MobOrderSystem _order = default!;
    [Dependency] private MobPatrolSystem _patrol = default!;
    [Dependency] private MobPullBackSystem _pullBack = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan GroupInterval = TimeSpan.FromSeconds(1);

    private readonly Dictionary<int, MobSquadGroup> _groups = new();
    private readonly HashSet<EntityUid> _joining = new();
    private readonly List<int> _emptyGroups = new();
    private readonly List<(EntityUid Uid, float Distance)> _contact = new();
    private int _nextGroup;
    private TimeSpan _nextGroupUpdate;

    private void InitializeGroups()
    {
        SubscribeLocalEvent<MobSquadComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<MobSquadComponent, NPCSteeringEvent>(OnSteering);
    }

    private void OnStartup(Entity<MobSquadComponent> ent, ref ComponentStartup args)
    {
        _joining.Add(ent);
    }

    /// <summary>
    /// Has the squad of a member that died with no ally near notice it is gone after its missing delay.
    /// </summary>
    public void Missed(EntityUid uid)
    {
        if (!TryGetGroup(uid, out var group)
            || !TryComp<MobSquadComponent>(uid, out var squad)
            || squad.MissingDelay <= TimeSpan.Zero)
            return;

        group.Missing = uid;
        group.MissingAt = _timing.CurTime + squad.MissingDelay;
    }

    /// <summary>Gets the squad the mob belongs to.</summary>
    public bool TryGetGroup(EntityUid uid, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MobSquadGroup? group)
    {
        group = null;
        return TryComp<MobSquadComponent>(uid, out var squad) && squad.Squad != 0
            && _groups.TryGetValue(squad.Squad, out group);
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
            group.Members.Remove(ent);
            if (group.Members.Count == 0)
                _groups.Remove(group.Id);
        }

        ent.Comp.Squad = 0;
        ent.Comp.Role = MobSquadRole.None;
    }

    /// <summary>Puts the mob in a nearby squad of its faction and home grid, or starts a squad.</summary>
    private void Join(Entity<MobSquadComponent> ent)
    {
        if (!TryComp<NpcFactionMemberComponent>(ent, out var member) || member.Factions.Count == 0)
            return;

        var faction = member.Factions.Select(f => f.Id).Min()!;
        var xform = Transform(ent);
        var grid = CompOrNull<MobLeashComponent>(ent)?.HomeGrid ?? xform.GridUid;
        var position = _transform.GetMapCoordinates(ent, xform);
        foreach (var group in _groups.Values)
        {
            if (group.Faction != faction || group.Grid != grid || !Near(group, position, ent.Comp.SquadRange))
                continue;

            Add(group, ent);
            return;
        }

        var created = new MobSquadGroup { Id = ++_nextGroup, Faction = faction, Grid = grid };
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

                group.Members.RemoveAt(i);
            }

            Split(group);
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

            if (group.Missing is not { } missing || now < group.MissingAt)
                continue;

            group.Missing = null;
            if (awake
                && now - group.LastContact > Comp<MobSquadComponent>(group.Members[0]).MissingDelay
                && _patrol.Unfound(missing))
                _bark.TryBark(group.Members[0], MobBarkKind.Missing, group.Members.Count);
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

            group.Members.RemoveAt(i);
            squad.Squad = 0;
            squad.Role = MobSquadRole.None;
            _joining.Add(member);
        }
    }

    /// <summary>Starts or ends a squad rout, and makes the squad surrender once enough members have.</summary>
    private void UpdateBreak(MobSquadGroup group, MobSquadComponent lead, TimeSpan now, bool contact,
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

    /// <summary>Recomputes the squad's confidence, retreat and roles from the first member's settings.</summary>
    private void UpdateGroup(MobSquadGroup group, TimeSpan now)
    {
        var lead = Comp<MobSquadComponent>(group.Members[0]);
        var hurt = 0f;
        var guns = 0f;
        var hostileGuns = 0;
        var fleeing = 0;
        var surrendered = 0;
        var leaderSurrendered = false;
        var leader = false;
        var axis = Vector2.Zero;
        var known = 0;
        _contact.Clear();
        foreach (var member in group.Members)
        {
            hurt += Hurt(member);
            // A gun counts for less as its ammo runs down, so a squad short of ammo falls back sooner.
            if (_ai.HasGun(member) && !_ai.HasEmptyGun(member))
            {
                guns += _inventory.GetAmmoState(member) switch
                {
                    MobAmmoState.Plenty => 1f,
                    MobAmmoState.Low => lead.LowAmmoGun,
                    _ => lead.LastAmmoGun,
                };
            }

            if (TryComp<MobMoraleComponent>(member, out var morale) && !morale.LastStand)
            {
                if (morale.State == MobMoraleState.Flee)
                    fleeing++;
                else if (morale.State == MobMoraleState.Surrender)
                {
                    surrendered++;
                    leaderSurrendered |= HasComp<MobLeaderComponent>(member);
                }
            }

            leader |= HasComp<MobLeaderComponent>(member);
            if (!TryComp<MobSensesComponent>(member, out var senses))
                continue;

            known += senses.Hostiles;
            if (senses.Hostile == null)
                continue;

            hostileGuns = Math.Max(hostileGuns, senses.Guns);
            _contact.Add((member, senses.HostileDistance));
            var own = _transform.GetMapCoordinates(member);
            if (senses.HostilePosition.MapId == own.MapId)
                axis += own.Position - senses.HostilePosition.Position;
        }

        leader = UpdateLeader(group, lead, leader, now);
        var count = group.Members.Count;
        var strength = guns + hostileGuns <= 0f ? 1f : guns / (guns + hostileGuns);
        group.Confidence = Math.Clamp(lead.AliveWeight * count / Math.Max(1, group.Start)
            + lead.HealthWeight * (1f - hurt / count)
            + lead.GunWeight * strength
            + (leader ? lead.LeaderBonus : 0f)
            - lead.FleePenalty * (fleeing + surrendered), 0f, 1f);

        var contact = _contact.Count > 0;
        if (contact)
            group.LastContact = now;

        UpdateBreak(group, lead, now, contact, fleeing, surrendered, leaderSurrendered);

        // Falling back in waves needs someone to cover with fire.
        if (!group.Retreating
            && contact
            && count >= 2
            && group.Confidence < lead.RetreatBelow
            && (guns > 0f || !lead.RetreatNeedsGuns))
        {
            group.Retreating = true;
            group.Wave = 0;
            group.NextSwap = now + lead.SwapTime;
            foreach (var member in group.Members)
            {
                _ai.Record(member, MobDecisionKind.Retreat, null, group.Confidence);
            }
        }
        else if (group.Retreating
            && (group.Confidence >= lead.RecoverAbove || known == 0 || now - group.LastContact > lead.RetreatLinger))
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

    /// <summary>
    /// Whether the squad is led. A squad with no leader elects its least hurt armed member, at once when it never
    /// had one and after the succession time when it lost one.
    /// </summary>
    private bool UpdateLeader(MobSquadGroup group, MobSquadComponent lead, bool leader, TimeSpan now)
    {
        if (leader)
        {
            group.HadLeader = true;
            group.Acting = null;
            group.LeaderLostAt = TimeSpan.Zero;
            return true;
        }

        if (!group.HadLeader && !lead.ElectLeader)
            return false;

        if (group.Acting is { } acting && group.Members.Contains(acting))
            return true;

        if (group.HadLeader)
        {
            if (group.Acting != null || group.LeaderLostAt == TimeSpan.Zero)
            {
                group.Acting = null;
                group.LeaderLostAt = now;
            }

            if (now - group.LeaderLostAt < lead.Succession)
                return false;
        }

        if (group.Members.Count < lead.ElectMinSize)
            return false;

        EntityUid? pick = null;
        var least = float.MaxValue;
        foreach (var member in group.Members)
        {
            var hurt = Hurt(member);
            if (hurt >= least || !_ai.HasGun(member) && !lead.Melee)
                continue;

            least = hurt;
            pick = member;
        }

        if (pick is not { } elected)
            return false;

        if (lead.ElectLeader && _ai.AddTrait(elected, lead.LeaderTrait))
        {
            _ai.Record(elected, MobDecisionKind.LeaderElected, null, group.Members.Count);
            group.HadLeader = true;
            group.LeaderLostAt = TimeSpan.Zero;
            return true;
        }

        // Without the trait the member only brings the leader bonus back.
        group.Acting = elected;
        return true;
    }

    /// <summary>Falls the squad back, with members in contact in two waves that take turns to move and cover.</summary>
    private void AssignRetreat(MobSquadGroup group, MobSquadComponent lead, TimeSpan now)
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
            // A member that can't get away covers instead of turning its back.
            var moving = (!inContact || index++ % 2 == group.Wave) && !_pullBack.MustStay(member);
            var role = moving ? MobSquadRole.FallBack : MobSquadRole.Cover;
            if (role == MobSquadRole.Cover && squad.Role != MobSquadRole.Cover)
                _order.Suppress(member, lead.SwapTime);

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
    private void AssignRoles(MobSquadGroup group, MobSquadComponent lead, Vector2 axis)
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

            if (i > 0 && suppressors < lead.Suppressors && _inventory.GetAmmoState(member) < MobAmmoState.Last)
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

    /// <summary>Keeps a walking member from treading on the heels of a squad member ahead of it.</summary>
    private void OnSteering(Entity<MobSquadComponent> ent, ref NPCSteeringEvent args)
    {
        if (ent.Comp.FollowGap <= 0f || !TryGetGroup(ent, out var group))
            return;

        foreach (var other in group.Members)
        {
            if (other == ent.Owner)
                continue;

            var to = _transform.GetWorldPosition(other) - args.WorldPosition;
            var distance = to.Length();
            if (distance <= 0.01f || distance > ent.Comp.FollowGap)
                continue;

            var dir = args.OffsetRotation.RotateVec(to / distance);
            var weight = 1f - distance / ent.Comp.FollowGap;
            for (var i = 0; i < SharedNPCSteeringSystem.InterestDirections; i++)
            {
                var result = Vector2.Dot(dir, NPCSteeringSystem.Directions[i]) * weight;
                if (result > 0f)
                    args.Steering.Danger[i] = MathF.Max(args.Steering.Danger[i], result);
            }
        }
    }
}

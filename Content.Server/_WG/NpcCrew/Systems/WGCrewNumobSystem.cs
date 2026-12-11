using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Shared.NPC.Systems;
using Robust.Shared.Player;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Crew are numob mobs (the Crew mob family) that keep their own rules of engagement. Numob's senses notice, see and
/// track the hostiles; <see cref="WGCrewWeaponSystem.Assess"/> only filters which of them a crewman may engage,
/// adding those the crew's own sources name (marked hostiles, the shared alert, radio sightings, an attack command).
/// What a crewman sees himself becomes his crew's last-seen point for it; a crewman who doesn't see a hostile knows it
/// at that point, or where a radio report placed it, and searches from there as numob does. A crewman's allies are
/// those his own weapons spare (<see cref="WGCrewFriendlyFireSystem.IsCrewAlly"/>). His numob group
/// (<see cref="MobGroupKey"/>) is his crew on his post's grid. Their tree stays <c>WGCrewCompound</c>, which fights
/// through numob's combat subtree and takes commands.
/// </summary>
public sealed partial class WGCrewNumobSystem : EntitySystem
{
    [Dependency] private MobCommandSystem _commands = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private NumobSystem _numob = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGCrewAlertSystem _alerts = default!;
    [Dependency] private WGCrewFriendlyFireSystem _friendlyFire = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;

    private readonly HashSet<EntityUid> _seen = new();

    /// <summary>The crewman whose sense pass <see cref="_engage"/> was filled for.</summary>
    private EntityUid _passOwner;

    /// <summary>Whether the crew's rules let that crewman engage each hostile this pass, so each is judged once.</summary>
    private readonly Dictionary<EntityUid, bool> _engage = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewComponent, ComponentStartup>(OnStartup);
        // After the squad recalls its shared sightings, so the crew's rules filter those too.
        SubscribeLocalEvent<WGCrewComponent, MobSenseHostilesEvent>(OnSenseHostiles, after: [typeof(MobSquadSystem)]);
        SubscribeLocalEvent<WGCrewComponent, MobSensedHostilesEvent>(OnSensedHostiles);
        SubscribeLocalEvent<WGCrewComponent, MobAllyCheckEvent>(OnAllyCheck);
        SubscribeLocalEvent<WGCrewComponent, MobGroupKeyEvent>(OnGroupKey);
    }

    /// <summary>Prefix that keeps a crew's group name apart from the faction names other mobs group by.</summary>
    public const string GroupPrefix = "crew:";

    /// <summary>A crewman's numob group is his crew, on his post's grid when he has a post.</summary>
    private void OnGroupKey(Entity<WGCrewComponent> ent, ref MobGroupKeyEvent args)
    {
        if (string.IsNullOrEmpty(ent.Comp.Group))
            return;

        args.Name = GroupPrefix + ent.Comp.Group;
        if (ent.Comp.Post is { } post)
            args.Grid = post.EntityId;
    }

    /// <summary>Makes every crewman a numob mob, including a profile body that becomes crew after it spawned.</summary>
    private void OnStartup(Entity<WGCrewComponent> ent, ref ComponentStartup args)
    {
        EnsureComp<NumobComponent>(ent);
        EnsureComp<NumobHostedComponent>(ent);
    }

    /// <summary>A crewman run by the AI counts as allies exactly those his own weapons would spare.</summary>
    private void OnAllyCheck(Entity<WGCrewComponent> ent, ref MobAllyCheckEvent args)
    {
        if (!HasComp<ActorComponent>(ent))
            args.Ally = _friendlyFire.IsCrewAlly(ent, args.Other);
    }

    /// <summary>Adds the hostiles the crew's sources name to the pass, then keeps only those the crew's rules let him engage.</summary>
    private void OnSenseHostiles(Entity<WGCrewComponent> ent, ref MobSenseHostilesEvent args)
    {
        var hostiles = args.Hostiles;
        _seen.Clear();
        _seen.UnionWith(hostiles);

        foreach (var target in _factions.GetHostiles(ent.Owner))
        {
            Add(hostiles, target);
        }

        if (Transform(ent).GridUid is { } grid)
        {
            foreach (var target in _alerts.GetSharedHostiles(grid, ent.Comp.Group))
            {
                Add(hostiles, target);
            }
        }

        foreach (var target in ent.Comp.RadioSightings.Keys)
        {
            Add(hostiles, target);
        }

        var attack = _commands.AttackTarget(ent);
        if (attack is { } ordered)
            Add(hostiles, ordered);

        var uid = ent.Owner;
        _passOwner = uid;
        _engage.Clear();
        for (var i = hostiles.Count - 1; i >= 0; i--)
        {
            if (!MayEngage(uid, hostiles[i], attack))
                hostiles.RemoveAt(i);
        }

        var known = args.Known;
        for (var i = known.Count - 1; i >= 0; i--)
        {
            if (!MayEngage(uid, known[i].Uid, attack))
                known.RemoveAt(i);
        }
    }

    /// <summary>
    /// Once numob has seen what it sees, shares the crewman's own sightings with his crew and places the hostiles only
    /// his crew or the radio tell of where they were last seen.
    /// </summary>
    private void OnSensedHostiles(Entity<WGCrewComponent> ent, ref MobSensedHostilesEvent args)
    {
        var uid = ent.Owner;
        if (uid != _passOwner || !TryComp<MobSensesComponent>(uid, out var senses))
            return;

        var attack = _commands.AttackTarget(uid);
        var now = args.Now;
        if (Transform(uid).GridUid is { } grid)
        {
            var group = ent.Comp.Group;
            foreach (var entry in args.Known)
            {
                if (entry.Visible)
                    _alerts.ReportSeen(grid, group, entry.Uid, entry.Position);
            }

            foreach (var target in _alerts.GetSharedHostiles(grid, group))
            {
                if (target != attack && _engage.GetValueOrDefault(target)
                    && _alerts.TryGetLastSeen(grid, group, target, out var at, out var when))
                    _senses.Recall((uid, senses), target, at, when, now);
            }
        }

        foreach (var (target, until) in ent.Comp.RadioSightings)
        {
            if (target == attack || now >= until || !_engage.GetValueOrDefault(target))
                continue;

            // A sighting put on the crewman without a place, as a test or an admin might, is pinned where it stands now.
            if (!ent.Comp.RadioSightingsAt.TryGetValue(target, out var heard))
            {
                heard = (_numob.Anchor(_transform.GetMapCoordinates(target)), now);
                ent.Comp.RadioSightingsAt[target] = heard;
            }

            _senses.Recall((uid, senses), target, heard.At, heard.When, now);
        }
    }

    /// <summary>Whether the crewman may engage the hostile: the command's target, or one the crew's rules allow.</summary>
    private bool MayEngage(EntityUid uid, EntityUid target, EntityUid? attack)
    {
        if (target == attack)
            return true;

        if (!_engage.TryGetValue(target, out var engage))
        {
            engage = _weapons.CanEngage(uid, target);
            _engage[target] = engage;
        }

        return engage;
    }

    /// <summary>Adds a hostile the crewman knows of from the crew's own sources, once.</summary>
    private void Add(List<EntityUid> hostiles, EntityUid target)
    {
        if (_seen.Add(target))
            hostiles.Add(target);
    }
}

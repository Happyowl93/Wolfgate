using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server.Construction;
using Content.Server.Construction.Components;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._Mono.Company;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Construction.Components;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Turns a whole crew on whoever downs one of them or tampers with their ship, however far off the rest are. Every
/// crewman aboard who may fight, pilot and gunners included, is told of him through numob
/// (<see cref="MobSensesSystem.Report"/>) and remembers him as an attacker. A crewman merely hit needs nothing here:
/// numob's ally alerts and radio pass his attacker on.
/// </summary>
public sealed partial class WGCrewRallySystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private NPCRetaliationSystem _retaliation = default!;
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private WGCrewSystem _crew = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;
    [Dependency] private MobAggroSystem _aggro = default!;
    [Dependency] private MobSensesSystem _senses = default!;

    /// <summary>The <see cref="MobAggroSystem"/> owner of the hostility a rally gives a crewman with no attack memory.</summary>
    public const string AggroOwner = "crew-rally";

    /// <summary>How long one person tampering with one ship counts as one act.</summary>
    private static readonly TimeSpan TamperSpacing = TimeSpan.FromSeconds(2);

    private readonly Dictionary<(EntityUid Grid, EntityUid Culprit), TimeSpan> _tampered = new();
    private readonly List<string> _groups = new();
    private readonly List<(EntityUid Grid, EntityUid Culprit)> _stale = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGCrewMemberDownEvent>(OnCrewDown);
        SubscribeLocalEvent<ConstructionComponent, ConstructionToolUseStartedEvent>(OnToolUse);
        SubscribeLocalEvent<AnchorableComponent, UnanchorAttemptEvent>(OnUnanchorAttempt);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _tampered.Clear());
    }

    /// <summary>A crewman downed: his crew turns on whoever did it, or on whoever last hurt him (numob's threat).</summary>
    private void OnCrewDown(ref WGCrewMemberDownEvent args)
    {
        if (!TryComp<WGCrewComponent>(args.Mob, out var crew) || HasComp<ActorComponent>(args.Mob)
            || _crew.HomeGrid(args.Mob, crew) is not { } grid)
            return;

        EntityUid? culprit = args.Origin is { } origin && !TerminatingOrDeleted(origin) ? _crew.Wielder(origin) : null;
        if (culprit == null && _senses.Sense(args.Mob) is { } senses && _timing.CurTime < senses.ThreatUntil)
            culprit = senses.Threat;
        if (culprit is { } who && (who == args.Mob || !HasComp<MobStateComponent>(who) || _crew.SameCrew(args.Mob, who)))
            culprit = null;

        Rally(grid, crew.Group, culprit);
    }

    private void OnToolUse(EntityUid uid, ConstructionComponent component, ConstructionToolUseStartedEvent args)
    {
        Tampered(uid, args.User);
    }

    private void OnUnanchorAttempt(EntityUid uid, AnchorableComponent component, UnanchorAttemptEvent args)
    {
        if (!args.Cancelled)
            Tampered(uid, args.User);
    }

    /// <summary>
    /// A stranger aboard an NPC ship damaging, cutting into or unbolting part of it: its crew turns on him. Not his
    /// own crew or company, and not someone the ship lets off.
    /// </summary>
    public void Tampered(EntityUid target, EntityUid culprit)
    {
        if (!HasComp<ActorComponent>(culprit) || HasComp<MobStateComponent>(target)
            || !TryComp(target, out TransformComponent? xform) || !xform.Anchored || xform.GridUid is not { } grid
            || Transform(culprit).GridUid != grid)
            return;

        var now = _timing.CurTime;
        var key = (grid, culprit);
        if (_tampered.TryGetValue(key, out var until) && now < until)
            return;

        if (WGCompanyFamily.Same(CompOrNull<CompanyComponent>(grid)?.CompanyName.Id, CompOrNull<CompanyComponent>(culprit)?.CompanyName.Id))
            return;

        // Every crew aboard is asked: one that counts him its own or lets him off speaks for the ship.
        _groups.Clear();
        var query = EntityQueryEnumerator<WGCrewComponent>();
        while (query.MoveNext(out var uid, out var crew))
        {
            if (HasComp<ActorComponent>(uid) || !_mobs.IsAlive(uid) || _crew.HomeGrid(uid, crew) != grid)
                continue;

            if (_crew.SameCrew(uid, culprit) || _crew.Forgives(uid, culprit))
                return;

            if (!_groups.Contains(crew.Group))
                _groups.Add(crew.Group);
        }

        if (_groups.Count == 0)
            return;

        Prune(now);
        _tampered[key] = now + TamperSpacing;
        foreach (var group in _groups)
            Rally(grid, group, culprit);

        var ev = new WGCrewShipTamperedEvent(grid, culprit);
        RaiseLocalEvent(ref ev);
    }

    /// <summary>Tells every crewman of a ship who may fight of the culprit, with an alert where he stands.</summary>
    public void Rally(EntityUid grid, string group, EntityUid? culprit)
    {
        if (culprit is not { } target || TerminatingOrDeleted(target) || !_mobs.IsAlive(target))
            return;

        var query = EntityQueryEnumerator<WGCrewComponent, HTNComponent>();
        while (query.MoveNext(out var uid, out var crew, out var htn))
        {
            if (uid == target || crew.Group != group || crew.Engagement == WGCrewEngagement.Never
                || HasComp<ActorComponent>(uid) || !_mobs.IsAlive(uid) || _crew.HomeGrid(uid, crew) != grid)
                continue;

            _senses.Report(uid, target, alert: true);
            Remember(uid, target);
            _weapons.ForgetThreat(uid);
            _htn.Replan(htn);
        }
    }

    /// <summary>
    /// Has a crewman remember the culprit as his own attacker, so station crew, who answer only their attackers, go
    /// after him too.
    /// </summary>
    private void Remember(EntityUid uid, EntityUid culprit)
    {
        if (TryComp<NPCRetaliationComponent>(uid, out var retaliation))
        {
            // Upstream never remembers a friendly-faction attacker; the crew still answers him.
            if (!_retaliation.TryRetaliate((uid, retaliation), culprit) && HasComp<MobStateComponent>(culprit)
                && !_crew.SameCrew(uid, culprit) && !_crew.Forgives(uid, culprit))
                _crew.Remember(uid, retaliation, culprit);
        }
        else if (!_factions.IsEntityFriendly(uid, culprit))
            _aggro.Claim(uid, culprit, AggroOwner);
    }

    private void Prune(TimeSpan now)
    {
        if (_tampered.Count < 64)
            return;

        _stale.Clear();
        foreach (var (key, until) in _tampered)
        {
            if (now >= until)
                _stale.Add(key);
        }

        foreach (var key in _stale)
            _tampered.Remove(key);
    }
}

using Content.Server._WG.CrewBarks;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.HTN;
using Content.Server._WG.ShipCommand;
using Content.Server.NPC.HTN;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Breaks for roster crew between duties: now and then, at Code Green with nothing else on, a crewman buys a snack or a
/// drink from a machine aboard, eats it in a free seat and puts the rubbish in a disposal unit, or just sits down a
/// while. What he does on one is the <c>WGCrewBreakCompound</c> tree in <c>htn.yml</c>; this system only says when a
/// break is due and calls one off when something comes up or it has run too long.
/// </summary>
public sealed class WGCrewDowntimeSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;
    [Dependency] private WGCrewWorkSystem _work = default!;
    [Dependency] private WGCrewReadinessSystem _readiness = default!;
    [Dependency] private WGCrewBarkSystem _barks = default!;
    [Dependency] private HTNSystem _htn = default!;

    private float _timer;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGShipPostStaffedEvent>(OnStaffed);
    }

    /// <summary>Roster crew take breaks, except at the helm and the guns.</summary>
    private void OnStaffed(ref WGShipPostStaffedEvent ev)
    {
        if (!TryComp<WGCrewComponent>(ev.Mob, out var crew) || crew.Duty is WGCrewDuties.Pilot or WGCrewDuties.Gunnery)
            return;
        var downtime = EnsureComp<WGCrewDowntimeComponent>(ev.Mob);
        downtime.NextBreak = _timing.CurTime + Gap(downtime);
    }

    /// <summary>Whether a crewman is on a break.</summary>
    public bool OnBreak(EntityUid uid) => TryComp<WGCrewDowntimeComponent>(uid, out var comp) && comp.OnBreak;

    /// <summary>Whether a crewman's next break has come up and he has nothing better to do.</summary>
    public bool Due(EntityUid uid)
    {
        return TryComp<WGCrewDowntimeComponent>(uid, out var comp) && !comp.OnBreak && _timing.CurTime >= comp.NextBreak
            && TryComp<WGCrewComponent>(uid, out var crew) && Free(uid, crew, Transform(uid))
            && crew.Post?.EntityId is { } home && !RoleAway(uid, crew, home);
    }

    /// <summary>Puts a crewman on a break, with a word about it. The break tree does the rest.</summary>
    public void StartBreak(EntityUid uid)
    {
        if (!TryComp<WGCrewDowntimeComponent>(uid, out var comp) || comp.OnBreak)
            return;
        comp.OnBreak = true;
        comp.Started = _timing.CurTime;
        comp.NextBreak = comp.Started + Gap(comp);
        _barks.Bark(uid, WGCrewBark.Break);
    }

    /// <summary>
    /// Calls a break off where it stands: the break plan he is running is dropped, which gets him up out of his seat,
    /// and he goes back to work holding whatever he holds.
    /// </summary>
    public void EndBreak(EntityUid uid)
    {
        if (!FinishBreak(uid) || !TryComp<HTNComponent>(uid, out var htn))
            return;
        if (htn.Plan is { } plan && BreakPlan(plan))
        {
            _htn.ShutdownTask(plan.CurrentOperator, htn.Blackboard, HTNOperatorStatus.Failed);
            _htn.ShutdownPlan(htn);
        }
        _htn.Replan(htn);
    }

    /// <summary>Marks a break over and sets when the next comes up, leaving his plan alone; false when he was on none.</summary>
    public bool FinishBreak(EntityUid uid)
    {
        if (!TryComp<WGCrewDowntimeComponent>(uid, out var comp) || !comp.OnBreak)
            return false;
        comp.OnBreak = false;
        comp.NextBreak = _timing.CurTime + Gap(comp);
        return true;
    }

    /// <summary>Whether a plan is one of the break tree's.</summary>
    private static bool BreakPlan(HTNPlan plan)
    {
        foreach (var task in plan.Tasks)
        {
            if (task.Operator is WGCrewStartBreakOperator or WGCrewEndBreakOperator)
                return true;
        }
        return false;
    }

    private TimeSpan Gap(WGCrewDowntimeComponent comp)
    {
        var spread = Math.Max(0, (comp.MaxGap - comp.MinGap).TotalSeconds);
        return comp.MinGap + TimeSpan.FromSeconds(_random.NextDouble() * spread);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _timer += frameTime;
        if (_timer < 1f)
            return;
        _timer = 0f;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<WGCrewDowntimeComponent, WGCrewComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var crew, out var xform))
        {
            if (comp.OnBreak && (!Free(uid, crew, xform) || now - comp.Started > comp.MaxBreak))
                EndBreak(uid);
        }
    }

    /// <summary>Whether he has nothing better to do than a break: Code Green, no fight, no job, no patient, no pest.</summary>
    private bool Free(EntityUid uid, WGCrewComponent crew, TransformComponent xform)
    {
        return _mobs.IsAlive(uid) && !HasComp<ActorComponent>(uid)
            && crew.Post?.EntityId is { } home && xform.GridUid == home
            && _readiness.Readiness(home) == WGCrewReadiness.Normal
            && !_weapons.HasLiveThreat(uid) && !_work.HasJob(uid)
            && CompOrNull<WGCrewMedicComponent>(uid)?.Patient == null
            && CompOrNull<WGCrewPestHunterComponent>(uid)?.Target == null
            && (CompOrNull<WGCrewBartenderComponent>(uid) is not { } bar || bar.Current == null && bar.Queue.Count == 0)
            && !EntityManager.System<WGCrewChefSystem>().HasJob(uid)
            && !EntityManager.System<WGCrewShelterSystem>().IsSheltering(uid);
    }

    /// <summary>Whether another crewman of his role on his ship is already on a break: one away at a time.</summary>
    private bool RoleAway(EntityUid uid, WGCrewComponent crew, EntityUid home)
    {
        var others = EntityQueryEnumerator<WGCrewDowntimeComponent, WGCrewComponent>();
        while (others.MoveNext(out var other, out var comp, out var otherCrew))
        {
            if (other != uid && comp.OnBreak && otherCrew.Role == crew.Role && otherCrew.Post?.EntityId == home)
                return true;
        }
        return false;
    }
}

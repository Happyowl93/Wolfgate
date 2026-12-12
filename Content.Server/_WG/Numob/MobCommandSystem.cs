using Content.Server._WG.Numob.HTN.Preconditions;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>
/// Lets outside systems, such as encounter directors, command mobs: move, retreat, hold, follow, attack or stand down.
/// Any HTN mob whose root task carries the command branches (<c>MobCommandPrecondition</c>) takes them, numob or not;
/// this system keeps the command, ends it when it is done or runs out, and raises <see cref="MobCommandEndedEvent"/>
/// on the mob.
/// </summary>
public sealed class MobCommandSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private HTNSystem _htn = default!;
    [Dependency] private MobAggroSystem _aggro = default!;
    [Dependency] private MobSensesSystem _senses = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>The <see cref="MobAggroSystem"/> owner of the aggro an attack command gives the mob on its target.</summary>
    public const string CommandAggro = "numob-command";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>How long a move, retreat or hold may have no path to its point before it fails.</summary>
    public static readonly TimeSpan UnreachableTime = TimeSpan.FromSeconds(3);
    private TimeSpan _nextCheck;

    /// <summary>Mobs whose command changed, which drop their plan on the next update.</summary>
    private readonly HashSet<EntityUid> _restart = new();
    private readonly List<EntityUid> _restarting = new();
    private readonly List<EntityUid> _clearing = new();

    /// <summary>Whether each root task reads commands, by root task ID.</summary>
    private readonly Dictionary<string, bool> _commandRoots = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<HTNCompoundPrototype>())
            _commandRoots.Clear();
    }

    /// <summary>Whether the mob takes commands: it is alive and its HTN root task reads them.</summary>
    public bool CanCommand(EntityUid mob)
    {
        return TryComp<HTNComponent>(mob, out var htn) && TakesCommands(htn.RootTask.Task) && _mobState.IsAlive(mob);
    }

    /// <summary>
    /// Whether the root task, through its subtrees, has a branch for a kind of command: a
    /// <see cref="MobCommandPrecondition"/> that names kinds, as the shared command subtrees do. Cached per root.
    /// </summary>
    public bool TakesCommands(string root)
    {
        if (_commandRoots.TryGetValue(root, out var takes))
            return takes;

        takes = ReadsCommands(root, new HashSet<string>());
        _commandRoots[root] = takes;
        return takes;
    }

    private bool ReadsCommands(string compound, HashSet<string> seen)
    {
        if (!seen.Add(compound) || !_proto.TryIndex<HTNCompoundPrototype>(compound, out var prototype))
            return false;

        foreach (var branch in prototype.Branches)
        {
            if (NamesKinds(branch.Preconditions))
                return true;

            foreach (var task in branch.Tasks)
            {
                if (task is HTNCompoundTask sub && ReadsCommands(sub.Task, seen)
                    || task is HTNPrimitiveTask primitive && NamesKinds(primitive.Preconditions))
                    return true;
            }
        }

        return false;
    }

    private static bool NamesKinds(List<HTNPrecondition> preconditions)
    {
        foreach (var precondition in preconditions)
        {
            if (precondition is MobCommandPrecondition { Kinds.Count: > 0 })
                return true;
        }

        return false;
    }

    /// <summary>
    /// Gives the mob a command in place of any it had. False when the mob takes no commands, or when another issuer's
    /// running command has a higher <see cref="MobCommand.Priority"/>.
    /// </summary>
    public bool Command(EntityUid mob, MobCommand command)
    {
        if (!CanCommand(mob) || command.Kind == MobCommandKind.None)
            return false;
        if (command.Kind is MobCommandKind.Move or MobCommandKind.Retreat or MobCommandKind.Hold
            && !command.Point.IsValid(EntityManager))
            return false;
        if (command.Kind is MobCommandKind.Follow or MobCommandKind.Attack
            && (command.Target is not { } target || TerminatingOrDeleted(target)))
            return false;

        var now = _timing.CurTime;
        if (TryComp<MobCommandComponent>(mob, out var current) && current.Kind != MobCommandKind.None
            && current.Issuer != command.Issuer && command.Priority < current.Priority
            && (current.Until == TimeSpan.Zero || now < current.Until))
            return false;

        var comp = current ?? EnsureComp<MobCommandComponent>(mob);
        var until = command.Duration > TimeSpan.Zero ? now + command.Duration : TimeSpan.Zero;

        // The same command again only renews it, so a director that repeats itself doesn't restart the plan.
        if (comp.Kind == command.Kind && comp.Point == command.Point && comp.Target == command.Target
            && comp.Range.Equals(command.Range) && comp.Fight == command.Fight)
        {
            comp.Until = until;
            comp.Issuer = command.Issuer;
            comp.Priority = command.Priority;
            return true;
        }

        if (comp.Kind != MobCommandKind.None)
            End((mob, comp), MobCommandEnd.Replaced, false);

        comp.Kind = command.Kind;
        comp.Point = command.Point;
        comp.Target = command.Target;
        comp.Range = command.Range;
        comp.Fight = command.Fight;
        comp.Until = until;
        comp.Issuer = command.Issuer;
        comp.Priority = command.Priority;

        if (comp.Kind == MobCommandKind.Attack)
            Mark((mob, comp));
        else if (comp.Kind == MobCommandKind.StandDown)
            _aggro.ReleaseAll(mob, MobSensesSystem.AlertAggro);

        Replan(mob);
        return true;
    }

    /// <summary>Commands every mob that takes commands; how many took it.</summary>
    public int CommandAll(IEnumerable<EntityUid> mobs, MobCommand command)
    {
        var count = 0;
        foreach (var mob in mobs)
        {
            if (Command(mob, command))
                count++;
        }

        return count;
    }

    /// <summary>Clears the mob's command, only if <paramref name="issuer"/> gave it when one is named.</summary>
    public void Clear(EntityUid mob, string? issuer = null)
    {
        if (TryComp<MobCommandComponent>(mob, out var comp) && comp.Kind != MobCommandKind.None
            && (issuer == null || comp.Issuer == issuer))
            End((mob, comp), MobCommandEnd.Cleared);
    }

    /// <summary>Clears every mob's command that <paramref name="issuer"/> gave.</summary>
    public void ClearByIssuer(string issuer)
    {
        _clearing.Clear();
        var query = EntityQueryEnumerator<MobCommandComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Kind != MobCommandKind.None && comp.Issuer == issuer)
                _clearing.Add(uid);
        }

        foreach (var uid in _clearing)
        {
            Clear(uid, issuer);
        }

        _clearing.Clear();
    }

    /// <summary>The mob's running command, if it has one.</summary>
    public bool TryGetCommand(EntityUid mob, out MobCommandKind kind, out string? issuer)
    {
        kind = MobCommandKind.None;
        issuer = null;
        if (!TryComp<MobCommandComponent>(mob, out var comp) || comp.Kind == MobCommandKind.None)
            return false;

        kind = comp.Kind;
        issuer = comp.Issuer;
        return true;
    }

    /// <summary>The kind of command the mob follows now, None without one.</summary>
    public MobCommandKind Kind(EntityUid mob)
    {
        return CompOrNull<MobCommandComponent>(mob)?.Kind ?? MobCommandKind.None;
    }

    /// <summary>The mob an attack command sends it after, or null.</summary>
    public EntityUid? AttackTarget(EntityUid mob)
    {
        return CompOrNull<MobCommandComponent>(mob) is { Kind: MobCommandKind.Attack } comp ? comp.Target : null;
    }

    /// <summary>Whether the mob may fight while it carries out its command.</summary>
    public bool MayFight(EntityUid mob)
    {
        return CompOrNull<MobCommandComponent>(mob) is not { Kind: not MobCommandKind.None } comp || comp.Fight;
    }

    /// <summary>Where the command sends the mob and how close counts as there. False with nowhere to go.</summary>
    public bool TryGetGoal(EntityUid mob, out EntityCoordinates goal, out float range)
    {
        goal = EntityCoordinates.Invalid;
        range = 0f;
        if (!TryComp<MobCommandComponent>(mob, out var comp))
            return false;

        range = comp.Range;
        switch (comp.Kind)
        {
            case MobCommandKind.Move:
            case MobCommandKind.Retreat:
            case MobCommandKind.Hold:
                goal = comp.Point;
                break;
            case MobCommandKind.Follow:
            case MobCommandKind.Attack:
                if (comp.Target is not { } target || TerminatingOrDeleted(target))
                    return false;
                goal = new EntityCoordinates(target, default);
                break;
            default:
                return false;
        }

        return goal.IsValid(EntityManager);
    }

    /// <summary>Whether the mob stands within range of where its command sends it.</summary>
    public bool AtGoal(EntityUid mob)
    {
        if (!TryGetGoal(mob, out var goal, out var range))
            return false;

        var own = _transform.GetMapCoordinates(mob);
        var there = _transform.ToMapCoordinates(goal);
        return own.MapId == there.MapId && (own.Position - there.Position).Length() <= range;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Copied out first: a plan's shutdown may give a mob a new command.
        _restarting.AddRange(_restart);
        _restart.Clear();
        foreach (var mob in _restarting)
        {
            Restart(mob);
        }

        _restarting.Clear();

        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + CheckInterval;
        var query = EntityQueryEnumerator<MobCommandComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Kind == MobCommandKind.None)
                continue;

            if (!CanCommand(uid))
                End((uid, comp), MobCommandEnd.Failed);
            else if (comp.Until != TimeSpan.Zero && now >= comp.Until)
                End((uid, comp), MobCommandEnd.Expired);
            else
                Check((uid, comp));
        }
    }

    /// <summary>
    /// Ends a move or retreat once there, a point the mob has long had no path to, an attack once the target is down
    /// and a follow once it is gone.
    /// </summary>
    private void Check(Entity<MobCommandComponent> ent)
    {
        var unreachable = ent.Comp.Unreachable != TimeSpan.Zero && _timing.CurTime - ent.Comp.Unreachable >= UnreachableTime;
        // A point whose grid went away can never be reached, and no path test would ever say so.
        if (ent.Comp.Kind is MobCommandKind.Move or MobCommandKind.Retreat or MobCommandKind.Hold
            && !ent.Comp.Point.IsValid(EntityManager))
        {
            End(ent, MobCommandEnd.Failed);
            return;
        }

        switch (ent.Comp.Kind)
        {
            case MobCommandKind.Move:
            case MobCommandKind.Retreat:
                if (AtGoal(ent))
                {
                    MoveHome(ent);
                    End(ent, MobCommandEnd.Done);
                }
                else if (unreachable)
                    End(ent, MobCommandEnd.Failed);
                break;
            case MobCommandKind.Hold:
                // Held there, the point is home, so a hard leash doesn't blind the mob to hostiles around it.
                if (AtGoal(ent))
                    MoveHome(ent);
                else if (unreachable)
                    End(ent, MobCommandEnd.Failed);
                break;
            case MobCommandKind.Follow:
                // A drone, cart or vehicle may be followed too: only a mob's death ends it.
                if (ent.Comp.Target is not { } followed || TerminatingOrDeleted(followed)
                    || HasComp<MobStateComponent>(followed) && !_mobState.IsAlive(followed))
                    End(ent, MobCommandEnd.Failed);
                break;
            case MobCommandKind.Attack:
                if (ent.Comp.Target is not { } target || TerminatingOrDeleted(target) || !_senses.IsFighting(target))
                    End(ent, MobCommandEnd.Done);
                else
                    Mark(ent);
                break;
        }
    }

    /// <summary>
    /// Notes whether the point of a move, retreat or hold has a path from the mob, from its command move's planning.
    /// One without a path for <see cref="UnreachableTime"/> fails the command.
    /// </summary>
    public void SetReachable(EntityUid mob, bool reachable)
    {
        if (!TryComp<MobCommandComponent>(mob, out var comp)
            || comp.Kind is not (MobCommandKind.Move or MobCommandKind.Retreat or MobCommandKind.Hold))
            return;

        if (reachable)
            comp.Unreachable = TimeSpan.Zero;
        else if (comp.Unreachable == TimeSpan.Zero)
            comp.Unreachable = _timing.CurTime;
    }

    /// <summary>Makes the point a mob was sent to its new leash home, so it stays there instead of walking back.</summary>
    private void MoveHome(Entity<MobCommandComponent> ent)
    {
        if (!TryComp<MobLeashComponent>(ent, out var leash) || !ent.Comp.Point.IsValid(EntityManager)
            || leash.Home == ent.Comp.Point)
            return;

        leash.Home = ent.Comp.Point;
        leash.HomeGrid = _transform.GetGrid(ent.Comp.Point);
    }

    /// <summary>Makes the attack target known to the mob and hostile to it, even for a mob that would rather flee.</summary>
    private void Mark(Entity<MobCommandComponent> ent)
    {
        if (ent.Comp.Target is not { } target)
            return;

        _aggro.Claim(ent, target, CommandAggro);
        if (TryComp<MobSensesComponent>(ent, out var senses))
            _senses.MarkHostile((ent, senses), _transform.GetMapCoordinates(target), null, target, _timing.CurTime);
    }

    private void End(Entity<MobCommandComponent> ent, MobCommandEnd reason, bool replan = true)
    {
        var kind = ent.Comp.Kind;
        var issuer = ent.Comp.Issuer;
        if (kind == MobCommandKind.Attack && ent.Comp.Target is { } target)
        {
            // A target that hit the mob keeps the aggro as long as the hit is remembered, as any attacker would.
            if (TryComp<MobSensesComponent>(ent, out var senses) && senses.Threat == target
                && _timing.CurTime < senses.ThreatUntil)
                _aggro.Claim(ent, target, MobSensesSystem.AlertAggro, senses.ThreatUntil);

            _aggro.Release(ent, target, CommandAggro);
        }

        ent.Comp.Kind = MobCommandKind.None;
        ent.Comp.Target = null;
        ent.Comp.Point = EntityCoordinates.Invalid;
        ent.Comp.Issuer = null;
        ent.Comp.Priority = MobCommand.Director;
        ent.Comp.Until = TimeSpan.Zero;
        ent.Comp.Unreachable = TimeSpan.Zero;

        var ev = new MobCommandEndedEvent(kind, issuer, reason);
        RaiseLocalEvent(ent, ref ev);
        if (replan)
            Replan(ent);
    }

    /// <summary>
    /// Has the mob drop its plan on the next update, so its next plan follows the new command. A plain replan isn't
    /// enough: HTN keeps the old plan over a new one through the same branches, such as one move for another. It
    /// waits for the update since a command may come from inside the mob's own plan, as through a hit it lands.
    /// </summary>
    private void Replan(EntityUid mob)
    {
        _restart.Add(mob);
    }

    /// <summary>Drops the mob's plan and any plan still being made, then has it plan again.</summary>
    private void Restart(EntityUid mob)
    {
        if (TerminatingOrDeleted(mob) || !TryComp<HTNComponent>(mob, out var htn))
            return;

        htn.PlanningToken?.Cancel();
        htn.PlanningToken = null;
        htn.PlanningJob = null;
        if (htn.Plan is { } plan)
        {
            _htn.ShutdownTask(plan.CurrentOperator, htn.Blackboard, HTNOperatorStatus.Failed);
            _htn.ShutdownPlan(htn);
        }

        _htn.Replan(htn);
    }
}

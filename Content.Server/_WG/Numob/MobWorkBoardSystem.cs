using Content.Server.NPC.HTN;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Opts a mob into shared rounds on its current grid.</summary>
[RegisterComponent]
public sealed partial class MobWorkerComponent : Component
{
    /// <summary>Types of work this mob can do.</summary>
    [DataField]
    public HashSet<string> Skills = new();

    /// <summary>Time on duty between breaks.</summary>
    [DataField]
    public TimeSpan Shift = TimeSpan.FromMinutes(5);

    /// <summary>Time off duty after a shift.</summary>
    [DataField]
    public TimeSpan Break = TimeSpan.FromSeconds(45);

    /// <summary>Current assignment, if any.</summary>
    [ViewVariables]
    public EntityUid? Post;

    internal TimeSpan ShiftEnd;
    internal TimeSpan Deadline;
    internal TimeSpan Started;
}

/// <summary>Offers a recurring task to one qualified worker at a time.</summary>
[RegisterComponent]
public sealed partial class MobWorkPostComponent : Component
{
    /// <summary>Required skill. Empty accepts any worker.</summary>
    [DataField]
    public string Skill = string.Empty;

    /// <summary>Higher values take precedence over distance.</summary>
    [DataField]
    public int Priority;

    /// <summary>Time spent at the post per visit.</summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(8);

    /// <summary>Minimum time between completed visits.</summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromMinutes(2);

    /// <summary>When the next visit is due.</summary>
    [ViewVariables]
    public TimeSpan Due;
}

/// <summary>Raised on the post when a worker finishes a visit.</summary>
[ByRefEvent]
public readonly record struct MobWorkCompletedEvent(EntityUid Worker);

/// <summary>Assigns due posts from the grid's place cache and runs visits through the shared job tree.</summary>
public sealed partial class MobWorkBoardSystem : EntitySystem, IMobJob
{
    [Dependency] private MobPlacesSystem _places = default!;
    [Dependency] private MobErrandSystem _errands = default!;
    [Dependency] private MobCommandSystem _commands = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly ProtoId<MobPlaceKindPrototype> Workplace = "WGPlaceWork";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(45);
    private TimeSpan _next;

    string IMobJob.JobName => "Rounds";
    int IMobJob.Priority => 10;
    IReadOnlyCollection<string> IMobJob.Stages { get; } = new[] { "Visit" };
    string IMobJob.Stage(EntityUid mob) => CompOrNull<MobWorkerComponent>(mob)?.Post != null ? "Visit" : MobJobSystem.Idle;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MobWorkerComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShutdown(Entity<MobWorkerComponent> ent, ref ComponentShutdown args)
    {
        Release(ent, false);
    }

    /// <summary>Whether this worker is between shifts.</summary>
    public bool OnBreak(EntityUid mob)
    {
        return TryComp<MobWorkerComponent>(mob, out var worker) && worker.ShiftEnd != TimeSpan.Zero
            && _timing.CurTime >= worker.ShiftEnd && _timing.CurTime < worker.ShiftEnd + worker.Break;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _next)
            return;

        _next = now + TimeSpan.FromSeconds(2);
        var workers = EntityQueryEnumerator<MobWorkerComponent, TransformComponent>();
        while (workers.MoveNext(out var mob, out var worker, out var xform))
        {
            if (worker.ShiftEnd == TimeSpan.Zero || now >= worker.ShiftEnd + worker.Break)
                worker.ShiftEnd = now + worker.Shift;

            if (!HasComp<ActiveNPCComponent>(mob) || !_mobs.IsAlive(mob) || OnBreak(mob)
                || _commands.Kind(mob) != MobCommandKind.None || xform.GridUid is not { } grid)
            {
                Release((mob, worker), false);
                continue;
            }

            if (worker.Post is { } post)
            {
                if (!Valid(mob, post) || now >= worker.Deadline)
                    Release((mob, worker), now >= worker.Deadline);
                continue;
            }

            if (TryComp<MapGridComponent>(grid, out var mapGrid))
                Assign((mob, worker), (grid, mapGrid), now);
        }
    }

    private bool Valid(EntityUid mob, EntityUid post)
    {
        return !TerminatingOrDeleted(post) && TryComp<MobWorkPostComponent>(post, out var work)
            && TryComp<MobWorkerComponent>(mob, out var worker)
            && (work.Skill.Length == 0 || worker.Skills.Contains(work.Skill))
            && !OnBreak(mob) && _commands.Kind(mob) == MobCommandKind.None
            && Transform(post).Anchored && Transform(post).GridUid == Transform(mob).GridUid
            && _errands.Claimant(post) == mob;
    }

    /// <summary>Prefer urgent posts, then the closest available post on this grid.</summary>
    private void Assign(Entity<MobWorkerComponent> worker, Entity<MapGridComponent> grid, TimeSpan now)
    {
        var origin = _transform.GetWorldPosition(worker);
        var best = float.MaxValue;
        var priority = int.MinValue;
        EntityUid? selected = null;
        foreach (var post in _places.Places(grid, _proto.Index(Workplace)))
        {
            if (!TryComp<MobWorkPostComponent>(post, out var work) || work.Due > now || work.Priority < priority
                || work.Skill.Length > 0 && !worker.Comp.Skills.Contains(work.Skill)
                || !Transform(post).Anchored || Transform(post).GridUid != grid.Owner || !_errands.Free(worker, post))
                continue;

            var distance = (origin - _transform.GetWorldPosition(post)).LengthSquared();
            if (work.Priority == priority && distance >= best)
                continue;

            selected = post;
            best = distance;
            priority = work.Priority;
        }

        if (selected is not { } target || !_errands.TryClaim(worker, target))
            return;

        worker.Comp.Post = target;
        worker.Comp.Deadline = now + Timeout;
    }

    bool IMobJob.Goal(EntityUid mob, out EntityCoordinates goal, out float? range)
    {
        range = 1.4f;
        goal = EntityCoordinates.Invalid;
        if (CompOrNull<MobWorkerComponent>(mob)?.Post is not { } post || !Valid(mob, post))
            return false;

        goal = Transform(post).Coordinates;
        return true;
    }

    HTNOperatorStatus IMobJob.Act(EntityUid mob, string stage)
    {
        if (!TryComp<MobWorkerComponent>(mob, out var worker) || worker.Post is not { } post || !Valid(mob, post)
            || !_interaction.InRangeUnobstructed(mob, post, 1.5f))
            return HTNOperatorStatus.Failed;

        var now = _timing.CurTime;
        var work = Comp<MobWorkPostComponent>(post);
        if (worker.Started == TimeSpan.Zero)
        {
            worker.Started = now;
            worker.Deadline = now + work.Duration + Timeout;
        }

        if (now < worker.Started + work.Duration)
            return HTNOperatorStatus.Continuing;

        work.Due = now + work.Interval;
        Release((mob, worker), false);
        var ev = new MobWorkCompletedEvent(mob);
        RaiseLocalEvent(post, ref ev);
        return HTNOperatorStatus.Finished;
    }

    void IMobJob.GoalEnded(EntityUid mob, MobJobEnd end)
    {
        if (TryComp<MobWorkerComponent>(mob, out var worker))
            Release((mob, worker), end == MobJobEnd.Failed);
    }

    private void Release(Entity<MobWorkerComponent> worker, bool failed)
    {
        if (worker.Comp.Post is not { } post)
            return;

        _errands.Release(worker, post);
        if (failed)
            _errands.Reject(worker, post, Timeout);
        worker.Comp.Post = null;
        worker.Comp.Started = TimeSpan.Zero;
    }
}

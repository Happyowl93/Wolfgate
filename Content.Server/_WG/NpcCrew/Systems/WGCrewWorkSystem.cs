using Content.Server._WG.Numob;
using System.Linq;
using Content.Server._WG.NpcCrew.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Cargo.Systems;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server._WG.Performance;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared._Mono.ShipRepair.Components;
using Content.Shared.Physics;
using Content.Shared.Repairable;
using Content.Shared.Shuttles.Components;
using Content.Shared.Stacks;
using Content.Shared.Tag;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>Assigns physical repair and cargo jobs to deck crew using normal hands, tools and walking.</summary>
public sealed partial class WGCrewWorkSystem : EntitySystem, IMobJob
{
    private static readonly IReadOnlyCollection<string> JobStages = MobJobSystem.StagesOf<WGCrewWorkStage>();

    int IMobJob.Priority => 60;
    string IMobJob.JobName => JobName;
    MobJobCategory IMobJob.Category => MobJobCategory.Duty;
    IReadOnlyCollection<string> IMobJob.Stages => JobStages;
    string IMobJob.Stage(EntityUid mob) => Stage(mob).ToString();
    int IMobJob.Revision(EntityUid mob) => _jobs.TryGetValue(mob, out var job) ? job.Id : 0;

    bool IMobJob.Goal(EntityUid mob, out EntityCoordinates goal, out float? range)
    {
        range = Reach;
        return LegDestination(mob, out goal);
    }

    /// <summary>A walk out for the job: the worker suits up for EVA unless the leg needs none.</summary>
    void IMobJob.GoalStarted(EntityUid mob)
    {
        if (_jobs.TryGetValue(mob, out var job) && NeedsEva(mob, job) && !_mobEva.Prepare(mob, ensure: true))
            Fail(job, false);
    }

    /// <summary>A path failure belongs to this worker, not the whole order.</summary>
    void IMobJob.GoalUnreachable(EntityUid mob, MobJobFailure failure)
    {
        if (_jobs.TryGetValue(mob, out var job))
            Defer(mob, job, failure);
    }

    /// <summary>A failed move can also follow a plan without a path, for example to a wall.</summary>
    void IMobJob.GoalEnded(EntityUid mob, MobJobEnd end)
    {
        if (!_jobs.TryGetValue(mob, out var job))
            return;

        if (end != MobJobEnd.Failed)
        {
            job.FirstFailedMove = null;
            return;
        }

        // A newly spawned wall can precede its navigation mesh. Allow short retries.
        job.FirstFailedMove ??= _timing.CurTime;
        if (_timing.CurTime - job.FirstFailedMove.Value >= NoProgress)
            Defer(mob, job, MobJobFailure.Blocked);
    }

    private const string JobName = "Work";

    /// <summary>Most jobs one group works at once on one grid.</summary>
    private const int ConcurrentJobs = 3;

    /// <summary>Capability that lets a crewman take repair and cargo work.</summary>
    private const string WorkSkill = "Maintenance";

    /// <summary>Capability that lets a crewman take repair work only.</summary>
    private const string RepairSkill = "Repair";

    private static int _nextJobId;

    HTNOperatorStatus IMobJob.Act(EntityUid mob, string stage)
    {
        switch (stage)
        {
            case nameof(WGCrewWorkStage.FetchTool):
                FetchTool(mob);
                break;
            case nameof(WGCrewWorkStage.Mend):
                return MobJobSystem.Until(Mend(mob));
            case nameof(WGCrewWorkStage.Rebuild):
                return MobJobSystem.Until(Rebuild(mob));
            case nameof(WGCrewWorkStage.Take):
                Take(mob);
                break;
            case nameof(WGCrewWorkStage.Unload):
                Unload(mob);
                break;
            case nameof(WGCrewWorkStage.Feed):
                Feed(mob);
                break;
        }

        return HTNOperatorStatus.Finished;
    }

    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedToolSystem _tools = default!;
    [Dependency] private WGCrewWeaponSystem _weapons = default!;
    [Dependency] private MobInventorySystem _mobInventory = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobEvaSystem _mobEva = default!;
    [Dependency] private Robust.Shared.Containers.SharedContainerSystem _containers = default!;
    [Dependency] private WGCrewPlannerSystem _planner = default!;
    [Dependency] private PricingSystem _pricing = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WGDockIndexSystem _dockIndex = default!;
    [Dependency] private MobNavigationSystem _navigation = default!;
    [Dependency] private MobJobSystem _mobJobs = default!;
    [Dependency] private MobErrandSystem _errands = default!;
    [Dependency] private MobCapabilitiesSystem _capabilities = default!;
    private readonly Dictionary<EntityUid, Job> _jobs = new();
    private readonly Dictionary<(EntityUid Grid, string Group), Skipped> _skipped = new();
    private readonly List<EntityUid> _workers = new();
    private readonly List<(EntityUid Item, EntityUid Place)> _lootCandidates = new();
    private float _timer;
    private bool _phased;
    [Dependency] private Robust.Shared.Random.IRobustRandom _random = default!;

    /// <summary>How long a worker may be away from a home grid it is not docked to before the job is dropped.</summary>
    private static readonly TimeSpan StrandedAfter = TimeSpan.FromSeconds(10);

    /// <summary>How long each leg of a job, out to the target and back with the cargo, may take before it is given up.</summary>
    private static readonly TimeSpan LegTime = TimeSpan.FromSeconds(120);

    /// <summary>How long a worker free to work may get no nearer to where he is walking before the target is given up.</summary>
    private static readonly TimeSpan NoProgress = TimeSpan.FromSeconds(10);

    /// <summary>How close the HTN walks a worker to his destination; the work operator's MoveTo uses InteractRange.</summary>
    private const float Reach = SharedInteractionSystem.InteractionRange;

    /// <summary>Where a worker can stand to reach something: its own tile or one beside it.</summary>
    private static readonly Vector2i[] StandingTiles =
    {
        new(0, 0), new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
    };

    public override void Initialize()
    {
        base.Initialize();
        InitializeStanding();
        SubscribeLocalEvent<WGCrewComponent, PlayerAttachedEvent>((Entity<WGCrewComponent> ent, ref PlayerAttachedEvent _) => CancelWorker(ent));
        SubscribeLocalEvent<WGCrewComponent, MobTraitsRemovedEvent>((Entity<WGCrewComponent> ent, ref MobTraitsRemovedEvent _) => CancelWorker(ent));
        SubscribeLocalEvent<WGCrewComponent, MobStandDownEvent>((Entity<WGCrewComponent> ent, ref MobStandDownEvent _) => CancelWorker(ent));
        SubscribeLocalEvent<Content.Shared.GameTicking.RoundRestartCleanupEvent>(_ =>
        {
            _jobs.Clear();
            _skipped.Clear();
            _looted.Clear();
            _workers.Clear();
            _lootCandidates.Clear();
            _timer = 0;
            _phased = false;
            _standing.Clear();
            _damaged.Clear();
        });
    }

    /// <summary>Incapacitated or dead workers cannot continue their assigned interaction.</summary>
    public void CancelWorker(EntityUid worker)
    {
        if (_jobs.TryGetValue(worker, out var job))
            EndJob(worker, job);
    }

    /// <summary>Whether the crewman currently holds a work job.</summary>
    public bool HasJob(EntityUid worker) => _jobs.ContainsKey(worker);

    /// <summary>Workers collecting cargo remain listed with their ship while visiting the supply grid.</summary>
    public EntityUid? HomeGrid(EntityUid worker)
    {
        if (!_jobs.TryGetValue(worker, out var job))
            return null;
        if (TerminatingOrDeleted(job.Grid) || TerminatingOrDeleted(worker))
        {
            EndJob(worker, job);
            return null;
        }
        return job.Grid;
    }

    /// <summary>Stops assigning work when the corresponding order is cancelled or paused.</summary>
    public void Cancel(EntityUid grid, string group)
    {
        foreach (var (worker, job) in _jobs.ToArray())
        {
            if (job.Grid == grid && job.Group == group)
                EndJob(worker, job);
        }
        _skipped.Remove((grid, group));
        _looted.Remove((grid, group));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_phased)
        {
            _phased = true;
            _timer = _random.NextFloat(); // random phase so the 1 Hz crew sweeps don't share a tick
        }
        _timer += frameTime;
        if (_timer < 1f)
            return;
        _timer = 0;
        TendPower();
        UpdateStanding();
        foreach (var (worker, job) in _jobs.ToArray())
        {
            if (KeepAssignment(worker, job) && Validate(worker, job))
            {
                CheckStranded(worker, job);
                if (_jobs.ContainsKey(worker))
                    CheckProgress(worker, job);
            }
        }
        foreach (var (key, skipped) in _skipped.ToArray())
        {
            if (TerminatingOrDeleted(key.Grid))
                _skipped.Remove(key);
            else
                skipped.Entities.RemoveWhere(uid => TerminatingOrDeleted(uid));
        }
        foreach (var key in _looted.Keys.ToArray())
        {
            if (TerminatingOrDeleted(key.Grid))
                _looted.Remove(key);
        }
    }

    /// <summary>Assigns the next job, returning a localized status key suffix or complete.</summary>
    public string Advance(EntityUid grid, string group, WGCrewObjectiveKind kind, EntityUid source)
    {
        var working = 0;
        foreach (var (worker, job) in _jobs.ToArray())
        {
            if (job.Grid != grid || job.Group != group)
                continue;
            if (KeepAssignment(worker, job))
                working++;
        }
        // Several hands work one order side by side, each on a target nobody else holds.
        if (working >= ConcurrentJobs)
            return "working";

        // A raid that has taken enough, run long enough or lost its prey takes what it has and goes.
        LootState? raid = null;
        if (kind == WGCrewObjectiveKind.Loot)
        {
            raid = RaidFor(grid, group);
            if (TerminatingOrDeleted(source) || raid.Taken >= LootLimit || _timing.CurTime - raid.Started >= LootTime)
                return Complete(grid, group);
        }

        _workers.Clear();
        var handsLeft = false;
        var crewQuery = EntityQueryEnumerator<WGCrewComponent, TransformComponent>();
        while (crewQuery.MoveNext(out var uid, out var crew, out var xform))
        {
            // Roles grant these (roles.yml): deckhands haul and repair, engineers repair beside them.
            var worksHere = _capabilities.Has(uid, WorkSkill)
                            || kind == WGCrewObjectiveKind.Repair && _capabilities.Has(uid, RepairSkill);
            if (crew.Group != group || !worksHere || !_mobs.IsAlive(uid) || HasComp<ActorComponent>(uid))
                continue;
            handsLeft = true;
            if (_jobs.ContainsKey(uid))
                continue;
            if (xform.GridUid == grid && (crew.Post?.EntityId ?? xform.GridUid) == grid
                && crew.Duty == WGCrewDuties.Guard && !_weapons.HasLiveThreat(uid)
                && !_mobJobs.Unsettled(uid))
                _workers.Add(uid);
        }
        if (_workers.Count == 0)
        {
            if (working > 0)
                return "working";
            if (raid == null)
                return "no-worker";
            // Hands still on the prey are waited for a while; with none left alive the raid is over.
            raid.IdleSince ??= _timing.CurTime;
            return !handsLeft || _timing.CurTime - raid.IdleSince.Value >= LootIdleLimit ? Complete(grid, group) : "no-worker";
        }
        if (raid != null)
            raid.IdleSince = null;

        // A missing tool or a personal path cooldown must not hide a second qualified worker.
        string? pending = null;
        foreach (var worker in _workers)
        {
            var ready = kind == WGCrewObjectiveKind.Loot || _mobEva.Prepare(worker, ensure: true);
            var result = TryAssignWork(worker, grid, group, kind, source, raid, ready);
            if (result == "working")
                return result;

            if (result != "complete")
                pending = result;
        }

        if (working > 0)
            return "working";
        if (pending == "no-eva")
            return NoEva(_workers[0]);
        return pending ?? Complete(grid, group);
    }

    private string TryAssignWork(EntityUid mob, EntityUid grid, string group, WGCrewObjectiveKind kind,
        EntityUid source, LootState? raid, bool ready)
    {
        var home = Comp<WGCrewComponent>(mob).Post ?? Transform(mob).Coordinates;
        var skipped = SkippedFor(grid, group, kind);
        var blocked = false;
        if (kind == WGCrewObjectiveKind.Repair)
        {
            foreach (var missing in MissingStructure(grid, mob))
            {
                if (missing is not { } at || Rebuilding(at))
                    continue;
                if (skipped.Coordinates.Contains(at) || !_errands.MayRetry(mob, (JobName, at)))
                {
                    blocked = true;
                    continue;
                }
                if (!ready && !SafeToMend(mob, at))
                    return "no-eva";
                return Assign(mob, new Job(grid, group, kind, grid, home, null, _timing.CurTime) { SrdCoordinates = at }) ? "working" : "work-blocked";
            }
            var noTool = false;
            var targets = EntityQueryEnumerator<RepairableComponent, DamageableComponent, TransformComponent>();
            while (targets.MoveNext(out var target, out var repair, out var damage, out var xform))
            {
                if (xform.GridUid != grid || damage.TotalDamage <= 0 || HasComp<MobStateComponent>(target) || Claimed(target))
                    continue;
                if (skipped.Entities.Contains(target) || _mobJobs.Avoids(mob, target))
                {
                    blocked = true;
                    continue;
                }
                var tool = FindTool(mob, repair);
                if (tool == null)
                {
                    noTool = true;
                    continue;
                }
                if (!ready && !SafeToMend(mob, xform.Coordinates))
                    return "no-eva";
                return Assign(mob, new Job(grid, group, kind, target, home, tool, _timing.CurTime)) ? "working" : "work-blocked";
            }
            return noTool ? "no-tool" : blocked ? "work-blocked" : "complete";
        }

        if (TerminatingOrDeleted(source))
            return "complete";
        // A raid takes a few things worth having and goes; it does not wait on what it gave up on.
        if (raid != null)
        {
            if (FindLoot(source, mob, skipped) is not { } loot)
                return "complete";

            raid.Stash ??= Stash(grid);
            if (raid.Stash.Count > 0)
                home = raid.Stash[raid.Assigned % raid.Stash.Count];
            if (!Assign(mob, new Job(grid, group, kind, loot, home, null, _timing.CurTime)))
                return "work-blocked";
            raid.Assigned++;
            return "working";
        }
        var items = Transform(source).ChildEnumerator;
        while (items.MoveNext(out var item))
        {
            if (Transform(item).Anchored)
                continue;
            var wanted = kind switch
            {
                WGCrewObjectiveKind.Salvage => HasComp<StackComponent>(item),
                _ => HasComp<BallisticAmmoProviderComponent>(item) && !HasComp<GunComponent>(item) && _mobInventory.GetAmmo(item) > 0
                     || TryComp<Content.Shared.Atmos.Components.GasTankComponent>(item, out var tank) && _mobEva.IsUsableSpare(item, tank, breather: mob),
            };
            if (!wanted || Claimed(item) || !HasStandingRoom(item))
                continue;
            if (skipped.Entities.Contains(item) || _mobJobs.Avoids(mob, item))
            {
                blocked = true;
                continue;
            }
            if (!ready)
                return "no-eva";
            return Assign(mob, new Job(grid, group, kind, item, home, null, _timing.CurTime)) ? "working" : "work-blocked";
        }
        return blocked ? "work-blocked" : "complete";
    }

    /// <summary>How many things a looting crew carries off before it has enough.</summary>
    private const int LootLimit = 4;

    /// <summary>How long a raid keeps sending hands out, and how long it waits for one to be free.</summary>
    private static readonly TimeSpan LootTime = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan LootIdleLimit = TimeSpan.FromSeconds(30);

    /// <summary>Most things a looter weighs up per trip, since pricing a full locker is not free.</summary>
    private const int LootCandidates = 128;

    /// <summary>Below this nothing is worth a trip; clothing has to be worth a good deal more.</summary>
    private const double LootFloor = 50;
    private const double ClothingFloor = 250;

    /// <summary>How many tiles clear of every docking port loot is put down.</summary>
    private const int StashClearance = 3;

    private static readonly ProtoId<TagPrototype> BedsheetTag = "Bedsheet";
    private static readonly ProtoId<TagPrototype> TrashTag = "Trash";

    private readonly Dictionary<(EntityUid Grid, string Group), LootState> _looted = new();

    private string Complete(EntityUid grid, string group)
    {
        _looted.Remove((grid, group));
        _skipped.Remove((grid, group));
        return "complete";
    }

    /// <summary>Work is waiting but no hand is ready for EVA: the first goes looking for a spare tank.</summary>
    private string NoEva(EntityUid mob)
    {
        _mobEva.SeekSpare(mob);
        return "no-eva";
    }

    private LootState RaidFor(EntityUid grid, string group)
    {
        if (!_looted.TryGetValue((grid, group), out var raid))
            _looted[(grid, group)] = raid = new LootState(_timing.CurTime);
        return raid;
    }

    private Skipped SkippedFor(EntityUid grid, string group, WGCrewObjectiveKind kind)
    {
        if (!_skipped.TryGetValue((grid, group), out var skipped) || skipped.Kind != kind)
            _skipped[(grid, group)] = skipped = new Skipped(kind);
        return skipped;
    }

    /// <summary>Allow another worker to try the same job while this one waits.</summary>
    private void Defer(EntityUid worker, Job job, MobJobFailure failure)
    {
        if (job.SrdCoordinates is { } at)
            _errands.HoldRetry(worker, (JobName, at), MobJobSystem.Cooldown(failure));
        else
            _mobJobs.Unreachable(worker, job.Deliver ?? job.Target, failure);
        Fail(job, false);
    }

    /// <summary>Ends a job, blacklisting its target for the order when the job failed through no fault of the worker's kit.</summary>
    private void Release(EntityUid worker, Job job)
    {
        if (job.Blame)
        {
            var skipped = SkippedFor(job.Grid, job.Group, job.Kind);
            if (job.SrdCoordinates is { } at)
                skipped.Coordinates.Add(at);
            else
                skipped.Entities.Add(job.Target);
        }
        EndJob(worker, job);
    }

    /// <summary>The single exit for a job: drops carried cargo and switches the welder off.</summary>
    private void EndJob(EntityUid worker, Job job)
    {
        if (!_jobs.TryGetValue(worker, out var current) || current != job)
            return;

        _jobs.Remove(worker);
        _mobJobs.Invalidate(worker);
        _errands.Release(worker, job.Target, job.Id);
        _mobJobs.ClearProgress(worker, JobName);
        if (TerminatingOrDeleted(worker))
            return;
        if (job.Returning && !TerminatingOrDeleted(job.Target) && _hands.IsHolding(worker, job.Target, out _))
            _hands.TryDrop(worker, job.Target);
        if (job.Tool is { } tool && !TerminatingOrDeleted(tool) && TryComp<WelderComponent>(tool, out var welder) && welder.Enabled)
            _tools.TurnOff((tool, welder), worker);
    }

    /// <summary>Drops a job whose worker has been off the home grid, with that grid undocked from where they stand, for too long.</summary>
    private void CheckStranded(EntityUid worker, Job job)
    {
        var here = Transform(worker).GridUid;
        if (here == job.Grid || here is { } grid && _navigation.TryNextGrid(grid, job.Grid, out _))
        {
            job.StrandedSince = null;
            return;
        }
        job.StrandedSince ??= _timing.CurTime;
        if (_timing.CurTime - job.StrandedSince.Value >= StrandedAfter)
            EndJob(worker, job);
    }

    /// <summary>
    /// Gives a job up when its worker, free to get on with it, has come no nearer to where he is walking for a while:
    /// stuck against a railing or a table, or with no way there at all. The target is skipped for the next pick.
    /// </summary>
    private void CheckProgress(EntityUid worker, Job job)
    {
        var now = _timing.CurTime;
        var elapsed = now - job.LastCheck;
        job.LastCheck = now;
        if (!_mobJobs.IsWalking(worker, this) || !LegDestination(worker, out var leg))
        {
            _mobJobs.ClearProgress(worker, JobName);
            return;
        }

        job.ActiveTime += elapsed;
        var waypoint = _navigation.Waypoint(worker, leg, Reach);
        var working = waypoint.Equals(leg) && _transform.InRange(Transform(worker).Coordinates, leg, Reach + 0.1f)
                      && CanAct(worker, job, leg);
        if (job.ActiveTime > LegTime || _mobJobs.Stalled(worker, JobName, waypoint, NoProgress, working))
            Defer(worker, job, MobJobFailure.Stalled);
    }

    /// <summary>Whether a worker at the end of a leg can act there, as <see cref="Ready"/> requires.</summary>
    private bool CanAct(EntityUid worker, Job job, EntityCoordinates leg)
    {
        if (job.SrdCoordinates != null || job.Returning)
            return _interaction.InRangeUnobstructed(worker, leg, range: Reach);
        var target = job.Tool is { } tool && tool != worker && !_hands.IsHolding(worker, tool, out _) ? tool : job.Target;
        return !TerminatingOrDeleted(target) && _interaction.InRangeUnobstructed(worker, Holder(target, worker) ?? target, range: Reach);
    }

    /// <summary>Whether a worker could stand beside something to take it: its own tile or one next to it is clear deck.</summary>
    private bool HasStandingRoom(EntityUid place)
    {
        var xform = Transform(place);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var tile = _maps.TileIndicesFor(grid, map, xform.Coordinates);
        foreach (var offset in StandingTiles)
        {
            var at = tile + offset;
            if (_maps.TryGetTileRef(grid, map, at, out var tileRef) && !tileRef.Tile.IsEmpty
                && !_turf.IsTileBlocked(grid, at, CollisionGroup.MobMask, map))
                return true;
        }

        return false;
    }

    /// <summary>Only a tool the crewman carries or has built in counts; loose tools on deck belong to whoever left them.</summary>
    private EntityUid? FindTool(EntityUid mob, RepairableComponent repair)
    {
        if (repair.Qualities.Any(quality => _tools.HasQuality(mob, quality)))
            return mob;
        foreach (var held in _hands.EnumerateHeld(mob))
        {
            if (repair.Qualities.Any(quality => _tools.HasQuality(held, quality)))
                return held;
        }
        return null;
    }

    /// <summary>
    /// Provides the next place to walk to without moving the worker or the cargo: the leg's destination, or on the
    /// way to another grid docked to his, the next step through the docking ports.
    /// </summary>
    public bool Goal(EntityUid mob, out EntityCoordinates coordinates)
    {
        if (!LegDestination(mob, out coordinates))
            return false;
        coordinates = _navigation.Waypoint(mob, coordinates, Reach);
        return true;
    }

    /// <summary>The current leg's destination, or false with the job over or due to end. Changes nothing.</summary>
    private bool LegDestination(EntityUid mob, out EntityCoordinates coordinates)
    {
        coordinates = default;
        if (!_jobs.TryGetValue(mob, out var job) || job.Failed || HasComp<ActorComponent>(mob) || !_mobs.IsAlive(mob)
            || _mobEva.OnErrand(mob) || !OwnsTarget(mob, job)
            || LostCargo(mob, job))
            return false;
        if (job.Returning)
        {
            if (job.Deliver is { } machine)
            {
                if (TerminatingOrDeleted(machine))
                    return false;

                coordinates = Transform(machine).Coordinates;
                return true;
            }

            coordinates = job.Home;
            return true;
        }
        if (job.SrdCoordinates is { } repairCoordinates)
        {
            coordinates = repairCoordinates;
            return true;
        }
        var target = job.Tool is { } tool && tool != mob && !_hands.IsHolding(mob, tool, out _) ? tool : job.Target;
        if (TerminatingOrDeleted(target))
            return false;
        // Something in a locker or crate is fetched from where the locker stands.
        coordinates = Transform(Holder(target, mob) ?? target).Coordinates;
        return true;
    }

    /// <summary>Whether the job's leg takes the worker out of breathable air: cargo carried home through good air does not.</summary>
    private bool NeedsEva(EntityUid mob, Job job)
    {
        if (job.Kind == WGCrewObjectiveKind.Loot || job.Deliver != null || job.Returning && InSafeAir(mob))
            return false;
        if (job.Kind != WGCrewObjectiveKind.Repair)
            return true;
        if (job.SrdCoordinates is { } at)
            return !SafeToMend(mob, at);
        return TerminatingOrDeleted(job.Target) || !SafeToMend(mob, Transform(job.Target).Coordinates);
    }

    /// <summary>Whether a repair needs no suit: the worker and the spot he mends are both in air he can breathe.</summary>
    private bool SafeToMend(EntityUid mob, EntityCoordinates at)
    {
        if (_mobEva.IsImmune(mob))
            return true;
        return _mobEva.InBreathableAir(mob, 0.1f) && at.EntityId is { Valid: true } grid
            && TryComp<MapGridComponent>(grid, out var map)
            && _mobEva.BreathableAt(mob, grid, _maps.TileIndicesFor(grid, map, at), 0.1f);
    }

    /// <summary>Close invalid assignments before counting workers or checking their progress.</summary>
    private bool KeepAssignment(EntityUid worker, Job job)
    {
        if (TerminatingOrDeleted(worker) || TerminatingOrDeleted(job.Grid) || !_mobs.IsAlive(worker)
            || HasComp<ActorComponent>(worker) || !OwnsTarget(worker, job))
        {
            EndJob(worker, job);
            return false;
        }

        // A dropped load cannot plan Unload, so the order must skip it here.
        if (!job.Failed && LostCargo(worker, job))
            Fail(job, true);
        if (!job.Failed)
            return true;

        Release(worker, job);
        return false;
    }

    /// <summary>Checks completion and EVA readiness during the periodic sweep.</summary>
    private bool Validate(EntityUid worker, Job job)
    {
        var done = job.Returning
            ? job.Deliver is { } machine && TerminatingOrDeleted(machine)
            : job.SrdCoordinates is { } at
                ? !MissingStructure(job.Grid, worker, at).Any()
                : TerminatingOrDeleted(job.Target)
                  || job.Tool is { } tool && tool != worker && TerminatingOrDeleted(tool);
        if (done)
        {
            EndJob(worker, job);
            return false;
        }

        if (!_mobEva.OnErrand(worker) && NeedsEva(worker, job) && !_mobEva.Prepare(worker, ensure: true))
        {
            Fail(job, false);
            Release(worker, job);
            return false;
        }

        return true;
    }

    /// <summary>Rebuilds use coordinates. Other assignments must still own the item or repair target.</summary>
    private bool OwnsTarget(EntityUid worker, Job job)
    {
        return job.Target == job.Grid || !TerminatingOrDeleted(job.Target)
            && _errands.Owns(worker, job.Target, MobClaimPurpose.Transport, job.Id);
    }

    /// <summary>Engineers starting a machine without bringing fuel have nothing to carry.</summary>
    private bool LostCargo(EntityUid worker, Job job)
    {
        return job.Returning && job.Deliver != job.Target && !_hands.IsHolding(worker, job.Target, out _);
    }

    /// <summary>Gives the worker the job and claims what it carries or works on for him until it ends.</summary>
    private bool Assign(EntityUid worker, Job job)
    {
        if (_jobs.ContainsKey(worker) || job.Target != job.Grid
            && !_errands.TryClaim(worker, job.Target, MobClaimPurpose.Transport, revision: job.Id))
            return false;

        _jobs.Add(worker, job);
        _mobJobs.Invalidate(worker);
        return true;
    }

    /// <summary>Whether a worker is already rebuilding the structure at these coordinates.</summary>
    private bool Rebuilding(EntityCoordinates at)
    {
        foreach (var job in _jobs.Values)
        {
            if (job.SrdCoordinates is { } other && MobJobSystem.SamePlace(other, at))
                return true;
        }

        return false;
    }

    /// <summary>The step the crewman's job is at, None with no job to get on with.</summary>
    public WGCrewWorkStage Stage(EntityUid mob)
    {
        return _jobs.TryGetValue(mob, out var job) && !job.Failed ? StageOf(mob, job) : WGCrewWorkStage.None;
    }

    private WGCrewWorkStage StageOf(EntityUid mob, Job job)
    {
        if (job.Deliver != null && job.Returning)
            return WGCrewWorkStage.Feed;
        if (job.SrdCoordinates != null)
            return WGCrewWorkStage.Rebuild;
        if (job.Returning)
            return WGCrewWorkStage.Unload;
        if (job.Tool is not { } tool)
            return WGCrewWorkStage.Take;
        return tool != mob && !_hands.IsHolding(mob, tool, out _) ? WGCrewWorkStage.FetchTool : WGCrewWorkStage.Mend;
    }

    /// <summary>
    /// The crewman's job, when it is at this step and he stands at the end of its leg within reach of what the step
    /// is done to. A waypoint on the way is only walked to.
    /// </summary>
    private Job? Ready(EntityUid mob, WGCrewWorkStage stage)
    {
        if (Stage(mob) != stage || !_jobs.TryGetValue(mob, out var job) || !LegDestination(mob, out var destination))
            return null;
        if (!_transform.InRange(Transform(mob).Coordinates, destination, Reach))
            return null;
        if (job.SrdCoordinates != null || job.Returning)
            return _interaction.InRangeUnobstructed(mob, destination, range: Reach) ? job : null;

        var target = stage == WGCrewWorkStage.FetchTool ? job.Tool!.Value : job.Target;
        return _interaction.InRangeUnobstructed(mob, Holder(target, mob) ?? target, range: Reach) ? job : null;
    }

    /// <summary>The engineer at the machine: feeds it the fuel he carries and switches it on.</summary>
    public void Feed(EntityUid mob)
    {
        if (Ready(mob, WGCrewWorkStage.Feed) is { Deliver: { } machine } job)
            Tend(mob, job, machine);
    }

    /// <summary>
    /// Works the built-in SRD on the missing tile or structure, every two seconds. False while it is still missing;
    /// the job ends when <see cref="Goal"/> finds it back.
    /// </summary>
    public bool Rebuild(EntityUid mob)
    {
        if (Ready(mob, WGCrewWorkStage.Rebuild) is not { SrdCoordinates: { } at } job)
        {
            // Beside the spot with something between him and it: no step from here rebuilds it, so it is skipped.
            if (Stage(mob) == WGCrewWorkStage.Rebuild && _jobs.TryGetValue(mob, out var blocked)
                && LegDestination(mob, out var leg) && _navigation.Waypoint(mob, leg, Reach).Equals(leg)
                && _transform.InRange(Transform(mob).Coordinates, leg, Reach))
                Fail(blocked, true);

            return true;
        }

        if (_timing.CurTime >= job.NextUse)
        {
            RaiseLocalEvent(mob, new AfterInteractEvent(mob, mob, null, at, true));
            job.NextUse = _timing.CurTime + TimeSpan.FromSeconds(2);
        }
        return false;
    }

    /// <summary>Puts the cargo down at home, which ends the job.</summary>
    public void Unload(EntityUid mob)
    {
        if (Ready(mob, WGCrewWorkStage.Unload) is not { } job)
            return;

        if (_hands.TryDrop(mob, job.Target))
            EndJob(mob, job);
        else
            Fail(job, true);
    }

    /// <summary>Picks the repair tool back up.</summary>
    public void FetchTool(EntityUid mob)
    {
        if (Ready(mob, WGCrewWorkStage.FetchTool) is { Tool: { } tool } job && !_hands.TryPickupAnyHand(mob, tool))
            Fail(job, true);
    }

    /// <summary>Works his tool on the damaged thing, a use at a time. False until it is whole, which ends the job.</summary>
    public bool Mend(EntityUid mob)
    {
        if (Ready(mob, WGCrewWorkStage.Mend) is not { Tool: { } tool } job)
            return true;

        if (!TryComp<DamageableComponent>(job.Target, out var damage) || damage.TotalDamage <= 0)
        {
            EndJob(mob, job);
            return true;
        }
        if (_timing.CurTime < job.NextUse)
            return false;
        if (TryComp<WelderComponent>(tool, out var welder) && !welder.Enabled)
            _tools.TurnOn((tool, welder), mob);
        if (tool == mob)
        {
            var use = new InteractUsingEvent(mob, mob, job.Target, Transform(job.Target).Coordinates);
            RaiseLocalEvent(job.Target, use);
        }
        else
        {
            _hands.TrySelect(mob, tool);
            _interaction.InteractUsing(mob, tool, job.Target, Transform(job.Target).Coordinates);
        }
        job.NextUse = _timing.CurTime + TimeSpan.FromSeconds(Comp<RepairableComponent>(job.Target).DoAfterDelay + 2);
        return false;
    }

    /// <summary>Picks the cargo up, out of its locker or crate if it is in one, and turns for home or the machine.</summary>
    public void Take(EntityUid mob)
    {
        if (Ready(mob, WGCrewWorkStage.Take) is not { } job)
            return;

        // A looter rifles lockers and crates: the thing is pulled out before it is picked up.
        if ((job.Kind == WGCrewObjectiveKind.Loot || job.Deliver != null) && Holder(job.Target, mob) != null
            && _containers.TryGetContainingContainer(job.Target, out var holding))
            _containers.Remove(job.Target, holding);
        if (!_hands.TryPickupAnyHand(mob, job.Target))
        {
            Fail(job, true);
            return;
        }
        job.Returning = true;
        _mobJobs.Invalidate(mob);
        // The way home has its own time limit.
        job.LastCheck = _timing.CurTime;
        job.ActiveTime = TimeSpan.Zero;
        job.FirstFailedMove = null;
        if (job.Kind == WGCrewObjectiveKind.Loot && _looted.TryGetValue((job.Grid, job.Group), out var raid))
            raid.Taken++;
    }

    /// <summary>The locker, crate or other container an item lies in, unless the worker himself holds it.</summary>
    private EntityUid? Holder(EntityUid item, EntityUid worker)
    {
        return _containers.TryGetContainingContainer(item, out var container) && container.Owner != worker
            ? container.Owner
            : null;
    }

    private bool Claimed(EntityUid item)
    {
        if (_errands.Claimant(item, MobClaimPurpose.Transport) != null)
            return true;
        foreach (var job in _jobs.Values)
        {
            if (job.Target == item)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The most valuable thing aboard a ship worth stealing: loose on the deck or in a locker or crate, not given up
    /// on, and not standing in bad air when the looter is in good air.
    /// </summary>
    private EntityUid? FindLoot(EntityUid source, EntityUid looter, Skipped skipped)
    {
        _lootCandidates.Clear();
        var children = Transform(source).ChildEnumerator;
        while (children.MoveNext(out var child) && _lootCandidates.Count < LootCandidates)
        {
            if (HasComp<Content.Shared.Item.ItemComponent>(child))
            {
                if (!Transform(child).Anchored)
                    _lootCandidates.Add((child, child));
                continue;
            }

            if (!TryComp<Content.Server.Storage.Components.EntityStorageComponent>(child, out var storage))
                continue;

            // A locked or welded crate keeps what is in it.
            if (TryComp<Content.Shared.Lock.LockComponent>(child, out var crateLock) && crateLock.Locked
                || TryComp<WeldableComponent>(child, out var weld) && weld.IsWelded)
                continue;

            foreach (var inside in storage.Contents.ContainedEntities)
            {
                if (_lootCandidates.Count >= LootCandidates)
                    break;
                if (HasComp<Content.Shared.Item.ItemComponent>(inside))
                    _lootCandidates.Add((inside, child));
            }
        }

        var inAir = InSafeAir(looter);
        var worth = new List<(EntityUid Item, EntityUid Place, double Price)>();
        foreach (var (item, place) in _lootCandidates)
        {
            if (Claimed(item) || _mobJobs.Avoids(looter, item) || skipped.Entities.Contains(item) || inAir && !InSafeAir(place))
                continue;
            var price = _pricing.GetPrice(item);
            if (IsClutter(item, price))
                continue;
            worth.Add((item, place, price));
        }

        // The dearest thing he can get to: something walled in or crammed in where nobody can stand is passed over.
        worth.Sort((a, b) => b.Price.CompareTo(a.Price));
        foreach (var (item, place, _) in worth)
        {
            if (HasStandingRoom(place))
                return item;
        }

        return null;
    }

    /// <summary>Bedding, trash, cheap clothes and anything else not worth carrying off.</summary>
    private bool IsClutter(EntityUid item, double price)
    {
        return price < LootFloor || _tags.HasAnyTag(item, BedsheetTag, TrashTag)
            || price < ClothingFloor && HasComp<ClothingComponent>(item);
    }

    /// <summary>Whether the air where something stands can be breathed without a suit, or he is immune to bad air.</summary>
    private bool InSafeAir(EntityUid uid)
    {
        return _mobEva.IsImmune(uid) || _mobEva.InBreathableAir(uid, 0.1f);
    }

    /// <summary>
    /// Where a raid puts its loot down aboard its own ship: the hold, clear of the airlocks, or failing that the open
    /// deck tile farthest from every docking port. Empty on a ship with neither, which keeps the worker's post.
    /// </summary>
    private List<EntityCoordinates> Stash(EntityUid grid)
    {
        var stash = new List<EntityCoordinates>();
        if (!TryComp<MapGridComponent>(grid, out var map))
            return stash;

        var ports = new List<Vector2i>();
        if (_dockIndex.DocksOn(grid) is { } docks)
        {
            foreach (var dock in docks)
                ports.Add(_maps.TileIndicesFor(grid, map, Transform(dock).Coordinates));
        }

        foreach (var tile in _planner.CargoTiles(grid, LootLimit))
        {
            var at = _maps.TileIndicesFor(grid, map, tile);
            if (ports.TrueForAll(port => Chebyshev(port, at) >= StashClearance))
                stash.Add(tile);
        }

        if (stash.Count > 0 || ports.Count == 0)
            return stash;

        // A small ship's hold is by its airlock: take the deck farthest from every port, breathable deck first.
        Vector2i? best = null;
        var bestDistance = -1;
        var bestSafe = false;
        var tiles = _maps.GetAllTiles(grid, map);
        while (tiles.MoveNext(out var tile))
        {
            var at = tile.Value.GridIndices;
            if (_turf.IsTileBlocked(grid, at, CollisionGroup.MobMask, map))
                continue;
            var safe = _planner.IsSafePost(grid, at, map);
            var distance = int.MaxValue;
            foreach (var port in ports)
            {
                distance = Math.Min(distance, Chebyshev(port, at));
            }
            if (bestSafe && !safe || safe == bestSafe && distance <= bestDistance)
                continue;
            best = at;
            bestDistance = distance;
            bestSafe = safe;
        }

        if (best is { } far)
            stash.Add(_maps.GridTileToLocal(grid, map, far));
        return stash;
    }

    private static int Chebyshev(Vector2i a, Vector2i b)
    {
        return Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    /// <summary>Marks a job failed; a blamed failure also keeps the order from picking the same target again.</summary>
    private static void Fail(Job job, bool blame)
    {
        job.Failed = true;
        job.Blame |= blame;
    }

    /// <summary>A raid under way: what it has taken, where it puts things down, and how long it has run.</summary>
    private sealed class LootState(TimeSpan started)
    {
        public readonly TimeSpan Started = started;
        public int Taken;
        public int Assigned;
        public TimeSpan? IdleSince;
        public List<EntityCoordinates>? Stash;
    }

    /// <summary>Targets an order gave up on, so the next pick moves on instead of repeating them.</summary>
    private sealed class Skipped(WGCrewObjectiveKind kind)
    {
        public readonly WGCrewObjectiveKind Kind = kind;
        public readonly HashSet<EntityCoordinates> Coordinates = new();
        public readonly HashSet<EntityUid> Entities = new();
    }

    private sealed class Job(EntityUid grid, string group, WGCrewObjectiveKind kind, EntityUid target,
        EntityCoordinates home, EntityUid? tool, TimeSpan started)
    {
        /// <summary>The assignment's revision: plans made for an older job are dropped.</summary>
        public readonly int Id = ++_nextJobId;
        public readonly EntityUid Grid = grid;
        public readonly string Group = group;
        public readonly WGCrewObjectiveKind Kind = kind;
        public readonly EntityUid Target = target;
        public readonly EntityUid? Tool = tool;
        public readonly EntityCoordinates Home = home;
        /// <summary>Time actually spent executing this leg, excluding interruptions.</summary>
        public TimeSpan ActiveTime;
        public TimeSpan LastCheck = started;
        public TimeSpan NextUse;
        public TimeSpan? StrandedSince;
        public TimeSpan? FirstFailedMove;
        public EntityCoordinates? SrdCoordinates;
        public bool Returning;
        public bool Failed;
        public bool Blame;

        /// <summary>A machine the cargo is fed to instead of being carried home: the engineer's fuel runs.</summary>
        public EntityUid? Deliver;
    }
}

/// <summary>The step a crewman's work job is at.</summary>
public enum WGCrewWorkStage : byte
{
    /// <summary>No job to get on with.</summary>
    None,

    /// <summary>Getting the repair tool back in hand.</summary>
    FetchTool,

    /// <summary>Working the tool on a damaged thing.</summary>
    Mend,

    /// <summary>Rebuilding a missing tile or structure with the built-in SRD.</summary>
    Rebuild,

    /// <summary>Picking the cargo up where it lies.</summary>
    Take,

    /// <summary>Carrying the cargo home to put it down.</summary>
    Unload,

    /// <summary>The engineer at a machine of the ship's plant, with its fuel or just to switch it on.</summary>
    Feed,
}

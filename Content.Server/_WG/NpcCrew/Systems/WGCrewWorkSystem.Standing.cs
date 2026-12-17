using Content.Server._WG.Dormancy;
using Content.Server._WG.NpcCrew.Components;
using Content.Shared._Mono.ShipRepair.Components;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Damage;
using Content.Shared.Mobs.Components;
using Content.Shared.Repairable;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._WG.NpcCrew.Systems;

/// <summary>
/// Standing repair: a ship that loses a tile or a recorded structure, or has something repairable damaged, is marked,
/// and its crew's hands able to repair mend it with no order queued until nothing is left to do. A marked ship is
/// looked at once every few seconds and a crew works at most <see cref="ConcurrentJobs"/> jobs, however much is broken.
/// </summary>
public sealed partial class WGCrewWorkSystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private WGDormancySystem _dormancy = default!;

    /// <summary>Marked ships looked at per one-second sweep, so a fleet's repair scans never share a tick.</summary>
    private const int StandingPerSweep = 2;

    /// <summary>
    /// How long after the first hit a ship is first looked at, so a salvo makes one look and not one per hit.
    /// </summary>
    private static readonly TimeSpan StandingSettle = TimeSpan.FromSeconds(3);

    /// <summary>How long a ship with work still left waits for its next look.</summary>
    private static readonly TimeSpan StandingRetry = TimeSpan.FromSeconds(5);

    /// <summary>Marked ships and when each is next looked at.</summary>
    private readonly Dictionary<EntityUid, TimeSpan> _damaged = new();
    private readonly List<EntityUid> _standing = new();
    private readonly HashSet<string> _standingGroups = new();
    private bool _standingRepair;

    private void InitializeStanding()
    {
        Subs.CVar(_config, NpcCrewCVars.StandingRepair, value => _standingRepair = value, true);
        SubscribeLocalEvent<TileChangedEvent>(OnStandingTileChanged);
        SubscribeLocalEvent<ShipRepairableComponent, EntityTerminatingEvent>(OnStandingStructureGone);
        SubscribeLocalEvent<RepairableComponent, DamageChangedEvent>(OnStandingDamaged);
    }

    private void OnStandingTileChanged(ref TileChangedEvent args)
    {
        MarkDamaged(args.Entity);
    }

    private void OnStandingStructureGone(Entity<ShipRepairableComponent> ent, ref EntityTerminatingEvent args)
    {
        MarkDamaged(Transform(ent).GridUid);
    }

    private void OnStandingDamaged(Entity<RepairableComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased && !HasComp<MobStateComponent>(ent))
            MarkDamaged(Transform(ent).GridUid);
    }

    /// <summary>Marks a ship with a repair record as having something to mend.</summary>
    private void MarkDamaged(EntityUid? grid)
    {
        if (_standingRepair && grid is { } uid && !_damaged.ContainsKey(uid) && HasComp<ShipRepairDataComponent>(uid)
            && MetaData(uid).EntityLifeStage == EntityLifeStage.MapInitialized)
            _damaged[uid] = _timing.CurTime + StandingSettle;
    }

    /// <summary>
    /// Hands the crews of marked ships repair jobs, and unmarks a ship once nothing is left or nobody can.
    /// </summary>
    private void UpdateStanding()
    {
        if (!_standingRepair)
        {
            _damaged.Clear();
            _standing.Clear();
            return;
        }

        var now = _timing.CurTime;
        if (_standing.Count == 0)
        {
            foreach (var (marked, due) in _damaged)
            {
                if (now >= due)
                    _standing.Add(marked);
            }
        }

        var objectives = EntityManager.System<WGCrewObjectiveSystem>();
        for (var i = 0; i < StandingPerSweep && _standing.Count > 0; i++)
        {
            var grid = _standing[^1];
            _standing.RemoveAt(_standing.Count - 1);
            if (!_damaged.ContainsKey(grid))
                continue;

            if (TerminatingOrDeleted(grid) || !HasComp<MapGridComponent>(grid))
            {
                _damaged.Remove(grid);
                continue;
            }

            _damaged[grid] = now + StandingRetry;
            if (!_dormancy.IsActive(grid))
                continue;

            _standingGroups.Clear();
            var query = EntityQueryEnumerator<WGCrewComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var crew, out var xform))
            {
                if ((crew.Post?.EntityId ?? xform.GridUid) == grid && _mobs.IsAlive(uid)
                    && (_capabilities.Has(uid, WorkSkill) || _capabilities.Has(uid, RepairSkill)))
                    _standingGroups.Add(crew.Group);
            }

            var left = false;
            foreach (var group in _standingGroups)
            {
                // A queued work order already hands out this crew's jobs.
                if (objectives.TryGetQueue(grid, group, out var queue) && queue.Count > 0
                    && queue[0].Kind is WGCrewObjectiveKind.Repair or WGCrewObjectiveKind.Resupply
                        or WGCrewObjectiveKind.Salvage or WGCrewObjectiveKind.Loot)
                {
                    left = true;
                    continue;
                }

                var status = Advance(grid, group, WGCrewObjectiveKind.Repair, grid);
                if (_numob.Tracing)
                    _numob.TraceEntity(grid, "repair", $"{group} {status}");
                if (status != "complete")
                    left = true;
            }

            if (!left)
                _damaged.Remove(grid);
        }
    }
}

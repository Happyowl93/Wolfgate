using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Shared._WG.NpcCrew;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.Ship;

/// <summary>
/// Has a numob crew see to its ship unasked: with the ship damaged and no alert on, a deckhand or engineer is put
/// on the next repair, with no order from the helm.
/// </summary>
public sealed partial class MobShipNeedsSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private WGCrewAlertSystem _alert = default!;
    [Dependency] private WGCrewObjectiveSystem _objectives = default!;
    [Dependency] private WGCrewSystem _crew = default!;
    [Dependency] private WGCrewWorkSystem _work = default!;

    private readonly Dictionary<(EntityUid Grid, string Group), Ship> _ships = new();
    private readonly Dictionary<(EntityUid Grid, string Group), MobShipCrewComponent> _crewed = new();
    private readonly List<(EntityUid Grid, string Group)> _gone = new();

    /// <summary>The work system's answer when every repair left was given up on.</summary>
    private const string Blocked = "work-blocked";

    private sealed class Ship
    {
        public TimeSpan NextSurvey;
        public TimeSpan? DamagedSince;
        public TimeSpan NextRetry;
    }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        _ships.Clear();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_ai.Running)
            return;

        _crewed.Clear();
        var query = EntityQueryEnumerator<MobShipCrewComponent, WGCrewComponent>();
        while (query.MoveNext(out var uid, out var ship, out var crew))
        {
            if (_mobState.IsAlive(uid) && _crew.HomeGrid(uid, crew) is { } grid)
                _crewed.TryAdd((grid, crew.Group), ship);
        }

        var now = _timing.CurTime;
        foreach (var (key, settings) in _crewed)
        {
            if (!_ships.TryGetValue(key, out var ship))
                _ships[key] = ship = new Ship();

            if (now < ship.NextSurvey)
                continue;

            ship.NextSurvey = now + TimeSpan.FromSeconds(settings.SurveyInterval);
            Survey(key.Grid, key.Group, ship, settings, now);
        }

        if (_ships.Count == _crewed.Count)
            return;

        _gone.Clear();
        foreach (var key in _ships.Keys)
        {
            if (!_crewed.ContainsKey(key))
                _gone.Add(key);
        }

        foreach (var key in _gone)
        {
            _ships.Remove(key);
        }
    }

    /// <summary>Whether the ship had damage to repair at its crew's last look.</summary>
    public bool IsDamaged(EntityUid grid, string group)
    {
        return _ships.TryGetValue((grid, group), out var ship) && ship.DamagedSince != null;
    }

    private void Survey(EntityUid grid, string group, Ship ship, MobShipCrewComponent settings, TimeSpan now)
    {
        if (!_work.NeedsRepair(grid, group))
        {
            ship.DamagedSince = null;
            return;
        }

        ship.DamagedSince ??= now;
        if (now < ship.DamagedSince.Value + TimeSpan.FromSeconds(settings.RepairReaction)
            || _alert.IsAlerted(grid, group))
            return;

        // The crew's own orders hand out work too: while one of those runs, it has the hands.
        if (_objectives.TryGetQueue(grid, group, out var items)
            && items.Count > 0
            && items[0].Kind is WGCrewObjectiveKind.Repair or WGCrewObjectiveKind.Resupply
                or WGCrewObjectiveKind.Salvage or WGCrewObjectiveKind.Loot)
            return;

        // What a hand could not reach is left out of later jobs. After a while the crew starts over and tries it again.
        if (_work.Advance(grid, group, WGCrewObjectiveKind.Repair, grid) != Blocked)
        {
            ship.NextRetry = TimeSpan.Zero;
            return;
        }

        if (ship.NextRetry == TimeSpan.Zero)
            ship.NextRetry = now + TimeSpan.FromSeconds(settings.RepairRetry);

        if (now < ship.NextRetry)
            return;

        ship.NextRetry = TimeSpan.Zero;
        _work.Cancel(grid, group);
    }
}

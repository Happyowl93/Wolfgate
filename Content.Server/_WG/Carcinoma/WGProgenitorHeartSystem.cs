using System.Linq;
using Content.Server._WG.Contracts;
using Content.Server._WG.Fauna;
using Content.Server._WG.LivingWorld;
using Content.Server._WG.Numob;
using Content.Shared._WG.Caverns;
using Content.Shared._WG.LivingWorld;
using Content.Shared.Audio;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Carcinoma;

/// <summary>Feeds an attached container while the crew holds the chamber against the heart's defenders.</summary>
public sealed partial class WGProgenitorHeartSystem : EntitySystem
{
    [Dependency] private SharedAmbientSoundSystem _ambient = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private WGContractSystem _contracts = default!;
    [Dependency] private WGReactiveFloraSystem _flora = default!;
    [Dependency] private FaunaHelperSystem _fauna = default!;
    [Dependency] private MobGroupSystem _groups = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private ItemSlotsSystem _slots = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;

    private const int Interval = 30;
    private const string Ichor = "WGProgenitorIchor";
    private readonly List<Vector2i> _tiles = new();
    private TimeSpan _nextCheck;

    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WGProgenitorHeartComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<WGProgenitorHeartComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<WGProgenitorHeartComponent, ItemSlotInsertAttemptEvent>(OnInsert);
        SubscribeLocalEvent<WGHeartDefenderComponent, MobGroupKeyEvent>(OnGroup);
        SubscribeLocalEvent<WGHeartDefenderComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        SubscribeLocalEvent<WGHeartDefenderComponent, MobStateChangedEvent>(OnDeath);
    }

    private void OnShutdown(Entity<WGProgenitorHeartComponent> ent, ref ComponentShutdown args)
    {
        _audio.Stop(ent.Comp.Heartbeat);
    }

    private void OnGroup(Entity<WGHeartDefenderComponent> ent, ref MobGroupKeyEvent args)
    {
        if (ent.Comp.Heart is { } heart)
            args.Name = $"WGHeart-{heart}";
    }

    private void OnInsert(Entity<WGProgenitorHeartComponent> ent, ref ItemSlotInsertAttemptEvent args)
    {
        if (ent.Comp.Delivered >= ent.Comp.Waves[^1].Yield ||
            !_solutions.TryGetRefillableSolution(args.Item, out _, out var liquid) ||
            liquid.AvailableVolume <= 0 || liquid.Volume != liquid.GetTotalPrototypeQuantity(Ichor))
            args.Cancelled = true;
    }

    private void OnExamine(Entity<WGProgenitorHeartComponent> ent, ref ExaminedEvent args)
    {
        var remaining = ent.Comp.Waves[^1].Yield - ent.Comp.Delivered;
        if (remaining <= 0)
            args.PushMarkup(Loc.GetString("wg-heart-dry"));
        else
            args.PushMarkup(Loc.GetString("wg-heart-status", ("remaining", remaining.ToString()),
                ("wave", ent.Comp.NextWave), ("waves", ent.Comp.Waves.Count)));
    }

    /// <inheritdoc/>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + TimeSpan.FromSeconds(1);
        var query = EntityQueryEnumerator<WGProgenitorHeartComponent>();
        while (query.MoveNext(out var uid, out var heart))
        {
            foreach (var (tile, count) in heart.Broods)
                Hatch((uid, heart), tile, count);

            heart.Broods.Clear();
            Pump((uid, heart));
        }

        var defenders = EntityQueryEnumerator<WGHeartDefenderComponent>();
        while (defenders.MoveNext(out var guard, out var defender))
        {
            var quickened = InSignal((guard, defender));
            if (defender.Quickened == quickened)
                continue;

            defender.Quickened = quickened;
            _movement.RefreshMovementSpeedModifiers(guard);
        }
    }

    private void OnSpeed(Entity<WGHeartDefenderComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.Quickened)
            args.ModifySpeed(1.2f);
    }

    /// <summary>Only the pack responds. Multiple conductors cannot stack or speed up the Avatar.</summary>
    private bool InSignal(Entity<WGHeartDefenderComponent> ent)
    {
        if (ent.Comp.Conductor || !HasComp<MobHiveComponent>(ent) || !_mobs.IsAlive(ent) ||
            !TryComp<WGProgenitorHeartComponent>(ent.Comp.Heart, out var heart))
            return false;

        foreach (var ally in heart.Defenders)
        {
            if (TryComp<WGHeartDefenderComponent>(ally, out var source) && source.Conductor &&
                !TerminatingOrDeleted(ally) && _mobs.IsAlive(ally) && _interaction.InRangeUnobstructed(ally, ent.Owner, 6f))
                return true;
        }

        return false;
    }

    private void OnDeath(Entity<WGHeartDefenderComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead ||
            ent.Comp.Heart is not { } uid || !TryComp<WGProgenitorHeartComponent>(uid, out var heart) ||
            Transform(uid).GridUid is not { } grid || Transform(ent).GridUid != grid ||
            !TryComp<MapGridComponent>(grid, out var map))
            return;

        if (ent.Comp.Specimen is { } specimen)
        {
            ent.Comp.Specimen = null;
            SpawnAttachedTo(specimen, Transform(ent).Coordinates);
        }

        if (ent.Comp.BroodSize <= 0)
            return;

        heart.Broods.Add((_map.TileIndicesFor(grid, map, Transform(ent).Coordinates), ent.Comp.BroodSize));
        ent.Comp.BroodSize = 0;
    }

    /// <summary>Hatch once on open floor around the broodmother. Discard overflow.</summary>
    private void Hatch(Entity<WGProgenitorHeartComponent> ent, Vector2i centre, int count)
    {
        if (Transform(ent).GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return;

        _fauna.GetFreeTiles(grid, map, centre, 1, FaunaTileShape.SquareNoCentre, _tiles);
        _random.Shuffle(_tiles);
        count = Math.Min(count, Math.Min(_tiles.Count, FreeSlots(ent.Comp)));
        for (var i = 0; i < count; i++)
            SpawnGuard(ent, "WGHeartSwarmer", _map.GridTileToLocal(grid, map, _tiles[i]));
    }

    /// <summary>Only a living player in sight of the pump can keep it running.</summary>
    private bool HasCrew(EntityUid heart)
    {
        var actors = EntityQueryEnumerator<ActorComponent>();
        while (actors.MoveNext(out var actor, out _))
        {
            if (!HasComp<WGHeartDefenderComponent>(actor) && _mobs.IsAlive(actor)
                && _interaction.InRangeUnobstructed(actor, heart, 5f))
                return true;
        }

        return false;
    }

    /// <summary>Advance one attended second. Carry a short fill over to the next vessel.</summary>
    public void Pump(Entity<WGProgenitorHeartComponent> ent)
    {
        var heart = ent.Comp;
        if (heart.Delivered >= heart.Waves[^1].Yield ||
            _slots.GetItemOrNull(ent.Owner, "collector") is not { } item || !HasCrew(ent.Owner) ||
            !_solutions.TryGetRefillableSolution(item, out var solution, out var liquid) ||
            liquid.AvailableVolume <= 0 || liquid.Volume != liquid.GetTotalPrototypeQuantity(Ichor))
            return;

        var index = heart.Seconds / Interval;
        var wave = heart.Waves[index];
        if (index == heart.NextWave)
        {
            if (!Defend(ent, wave))
                return;

            heart.NextWave++;
            _popup.PopupEntity(Loc.GetString("wg-heart-pulse", ("wave", heart.NextWave)), ent.Owner, PopupType.MediumCaution);
        }

        var start = index == 0 ? 0 : heart.Waves[index - 1].Yield;
        var target = start + FixedPoint2.New((wave.Yield - start) * (heart.Seconds % Interval + 1)) / Interval;
        var amount = FixedPoint2.Min(target - heart.Delivered, liquid.AvailableVolume);
        if (!_solutions.TryAddReagent(solution.Value, Ichor, amount))
            return;

        var previous = heart.Delivered;
        heart.Delivered += amount;
        React(ent, previous);
        if (heart.Delivered >= target)
            heart.Seconds++;

        if (liquid.AvailableVolume <= 0 || heart.Delivered >= heart.Waves[^1].Yield)
            _popup.PopupEntity(Loc.GetString("wg-heart-collect"), ent.Owner, PopupType.Medium);
    }

    /// <summary>Only newly collected ichor crosses a threshold, even on a partial fill.</summary>
    private void React(Entity<WGProgenitorHeartComponent> ent, FixedPoint2 previous)
    {
        // Post only after the first actual transfer, including a partial fill.
        if (previous == 0 && ent.Comp.Delivered > 0)
        {
            var posted = 0;
            foreach (var order in ent.Comp.Orders)
            {
                if (_contracts.PostOffer(order) != null)
                    posted++;
            }
            if (posted > 0)
                _popup.PopupEntity(Loc.GetString("wg-heart-orders", ("count", posted)), ent.Owner, PopupType.Medium);
        }

        var total = ent.Comp.Waves[^1].Yield;
        bool Crossed(int percent)
        {
            var threshold = FixedPoint2.New(total * percent) / 100;
            return previous < threshold && ent.Comp.Delivered >= threshold;
        }

        if (Crossed(10))
            Accelerate(ent, 1.25f, "wg-heart-quickens");
        for (var percent = 20; percent <= 90; percent += 10)
        {
            if (!Crossed(percent))
                continue;

            var perBand = percent >= 70 ? 3 : 2;
            if (percent % 20 == 0)
                WarnFloor(ent, "WGHeartAcidWarning", "wg-heart-acid", perBand);
            else
                WarnFloor(ent, "WGHeartTendrilWarning", "wg-heart-tendrils", perBand);
        }

        if (Crossed(70))
            Accelerate(ent, 1.6f, "wg-heart-races");
        if (Crossed(100))
            ent.Comp.Heartbeat = _audio.Stop(ent.Comp.Heartbeat);

        for (var count = 1; count <= 3; count++)
        {
            if (Crossed(25 * count))
                RaisePustules(ent, count + 2);
        }
    }

    /// <summary>Replace the idle ambience with one positional loop at the new tempo.</summary>
    private void Accelerate(Entity<WGProgenitorHeartComponent> ent, float pitch, LocId message)
    {
        _popup.PopupEntity(Loc.GetString(message), ent.Owner, PopupType.MediumCaution);
        if (!TryComp<AmbientSoundComponent>(ent, out var idle))
            return;

        _ambient.SetAmbience(ent, false, idle);
        _audio.Stop(ent.Comp.Heartbeat);
        var sound = idle.Sound;
        var parameters = sound.Params.WithLoop(true).WithVolume(idle.Volume)
            .WithMaxDistance(idle.Range).WithPitchScale(pitch);
        ent.Comp.Heartbeat = _audio.PlayPvs(sound, ent.Owner, parameters)?.Entity;
    }

    /// <summary>Track crew across the room, including players holding the approaches to the tap.</summary>
    private HashSet<Vector2i> CrewTiles(EntityUid grid, MapGridComponent map)
    {
        var crew = new HashSet<Vector2i>();
        var actors = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (actors.MoveNext(out var actor, out _, out var xform))
        {
            if (xform.GridUid == grid && !HasComp<WGHeartDefenderComponent>(actor) && _mobs.IsAlive(actor))
                crew.Add(_map.TileIndicesFor(grid, map, xform.Coordinates));
        }

        return crew;
    }

    /// <summary>Spread each response across the inner floor, middle and rim, aiming at crew first.</summary>
    private void WarnFloor(EntityUid uid, EntProtoId marker, LocId message, int perBand)
    {
        var xform = Transform(uid);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return;

        var centre = _map.TileIndicesFor(grid, map, xform.Coordinates);
        var crew = CrewTiles(grid, map);
        _fauna.GetFreeTiles(grid, map, centre, 10, FaunaTileShape.SquareNoCentre, _tiles, tile =>
        {
            if ((tile - centre).LengthSquared > 100 ||
                !_interaction.InRangeUnobstructed(uid, _map.GridTileToLocal(grid, map, tile), 10f))
                return false;

            foreach (var anchored in _map.GetAnchoredEntities(grid, map, tile))
            {
                if (HasComp<WGDigestiveAcidComponent>(anchored) || HasComp<WGReactiveFloraComponent>(anchored))
                    return false;
            }

            return true;
        });

        if (_tiles.Count == 0)
            return;

        _random.Shuffle(_tiles);
        _popup.PopupEntity(Loc.GetString(message), uid, PopupType.MediumCaution);
        for (var band = 0; band < 3; band++)
        {
            bool InBand(Vector2i tile) => (tile - centre).LengthSquared switch
            {
                <= 16 => band == 0,
                <= 49 => band == 1,
                _ => band == 2,
            };

            for (var i = 0; i < perBand; i++)
            {
                var index = _tiles.FindIndex(tile => InBand(tile) && crew.Contains(tile));
                if (index < 0)
                    index = _tiles.FindIndex(InBand);
                if (index < 0)
                    break;

                var tile = _tiles[index];
                SpawnAttachedTo(marker, _map.GridTileToLocal(grid, map, tile));
                _tiles.RemoveAll(other => (other - tile).LengthSquared < 9);
            }
        }
    }

    /// <summary>Space the bursts around the tap and skip blocked tiles.</summary>
    private void RaisePustules(EntityUid uid, int count)
    {
        var xform = Transform(uid);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return;

        var centre = _map.TileIndicesFor(grid, map, xform.Coordinates);
        _fauna.GetFreeTiles(grid, map, centre, 9, FaunaTileShape.SquareNoCentre, _tiles,
            tile => (tile - centre).LengthSquared is >= 9 and <= 81 &&
                _interaction.InRangeUnobstructed(uid, _map.GridTileToLocal(grid, map, tile), 9f));
        if (_tiles.Count == 0)
            return;

        _popup.PopupEntity(Loc.GetString("wg-heart-pustules"), uid, PopupType.MediumCaution);
        _random.Shuffle(_tiles);
        for (var i = 0; i < count && _tiles.Count > 0; i++)
        {
            var tile = _tiles[^1];
            var pod = SpawnAttachedTo("WGHeartPustule", _map.GridTileToLocal(grid, map, tile));
            _flora.Arm((pod, Comp<WGReactiveFloraComponent>(pod)));
            _tiles.RemoveAll(other => (other - tile).LengthSquared < 8);
        }
    }

    /// <summary>Bring defenders in around the rim. A sealed chamber cannot skip a response.</summary>
    private bool Defend(Entity<WGProgenitorHeartComponent> ent, WGHeartWave wave)
    {
        var xform = Transform(ent);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var count = wave.Guards.Count;
        if (count > FreeSlots(ent.Comp))
            return false;

        var centre = _map.TileIndicesFor(grid, map, xform.Coordinates);
        var crew = CrewTiles(grid, map);
        _fauna.GetFreeTiles(grid, map, centre, 11, FaunaTileShape.SquareNoCentre, _tiles,
            tile => (tile - centre).LengthSquared is >= 100 and <= 121 &&
                !crew.Any(player => (player - tile).LengthSquared < 25) &&
                _interaction.InRangeUnobstructed(ent.Owner, _map.GridTileToLocal(grid, map, tile), 11f));
        if (_tiles.Count < count)
            return false;

        _random.Shuffle(_tiles);
        for (var i = 0; i < count; i++)
            SpawnGuard(ent, wave.Guards[i], _map.GridTileToLocal(grid, map, _tiles[i]));

        return true;
    }

    private int FreeSlots(WGProgenitorHeartComponent heart)
    {
        heart.Defenders.RemoveWhere(uid => TerminatingOrDeleted(uid) || !_mobs.IsAlive(uid));
        return heart.MaxAlive - heart.Defenders.Count;
    }

    private void SpawnGuard(Entity<WGProgenitorHeartComponent> ent, EntProtoId proto, EntityCoordinates coordinates)
    {
        var guard = SpawnAttachedTo(proto, coordinates);
        Comp<WGHeartDefenderComponent>(guard).Heart = ent.Owner;
        _groups.Refresh(guard);
        ent.Comp.Defenders.Add(guard);
    }
}

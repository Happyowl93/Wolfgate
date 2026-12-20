using Content.Server._WG.Fauna;
using Content.Server._WG.Numob;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Carcinoma;

/// <summary>Feeds an attached container while the crew holds the chamber against the heart's defenders.</summary>
public sealed partial class WGProgenitorHeartSystem : EntitySystem
{
    [Dependency] private FaunaHelperSystem _fauna = default!;
    [Dependency] private MobGroupSystem _groups = default!;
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
        SubscribeLocalEvent<WGProgenitorHeartComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<WGProgenitorHeartComponent, ItemSlotInsertAttemptEvent>(OnInsert);
        SubscribeLocalEvent<WGHeartDefenderComponent, MobGroupKeyEvent>(OnGroup);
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
            Pump((uid, heart));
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

        heart.Delivered += amount;
        if (heart.Delivered >= target)
            heart.Seconds++;

        if (liquid.AvailableVolume <= 0 || heart.Delivered >= heart.Waves[^1].Yield)
            _popup.PopupEntity(Loc.GetString("wg-heart-collect"), ent.Owner, PopupType.Medium);
    }

    /// <summary>Bring defenders in around the rim. A sealed chamber cannot skip a response.</summary>
    private bool Defend(Entity<WGProgenitorHeartComponent> ent, WGHeartWave wave)
    {
        var xform = Transform(ent);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var heart = ent.Comp;
        heart.Defenders.RemoveWhere(uid => TerminatingOrDeleted(uid) || !_mobs.IsAlive(uid));
        var count = Math.Min(wave.Guards.Count, heart.MaxAlive - heart.Defenders.Count);
        if (count <= 0)
            return false;

        var centre = _map.TileIndicesFor(grid, map, xform.Coordinates);
        _fauna.GetFreeTiles(grid, map, centre, 6, FaunaTileShape.Ring, _tiles,
            tile => _interaction.InRangeUnobstructed(ent.Owner, _map.GridTileToLocal(grid, map, tile), 9f));
        if (_tiles.Count < count)
            return false;

        _random.Shuffle(_tiles);
        for (var i = 0; i < count; i++)
        {
            var guard = SpawnAttachedTo(wave.Guards[i], _map.GridTileToLocal(grid, map, _tiles[i]));
            Comp<WGHeartDefenderComponent>(guard).Heart = ent.Owner;
            _groups.Refresh(guard);
            heart.Defenders.Add(guard);
        }

        return true;
    }
}

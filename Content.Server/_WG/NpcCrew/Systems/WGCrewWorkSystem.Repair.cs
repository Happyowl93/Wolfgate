using System.Numerics;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Shared._Mono.ShipRepair.Components;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Charges.Systems;
using Content.Shared.Clothing;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Storage;
using Content.Shared.Whitelist;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.NpcCrew.Systems;

public sealed partial class WGCrewWorkSystem
{
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private SharedChargesSystem _charges = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobItemUseSystem _items = default!;
    [Dependency] private MobSensesSystem _senses = default!;

    private const string BeltSlot = "belt";

    /// <summary>Set by <see cref="MissingStructure"/> when it passed over a part the SRD lacks the charges for.</summary>
    private bool _srdShort;

    private void InitializeRepair()
    {
        SubscribeLocalEvent<WGCrewRepairComponent, MapInitEvent>(OnRepairKitMapInit, after: [typeof(LoadoutSystem)]);
    }

    /// <summary>Gives a deckhand its SRD after its loadout: in a bag, else on its belt, else in hand.</summary>
    private void OnRepairKitMapInit(Entity<WGCrewRepairComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.Srd is not { } proto)
            return;

        var srd = Spawn(proto, Transform(ent).Coordinates);
        if (_mobInventory.TakeInto(ent, srd)
            || !_inventory.TryGetSlotEntity(ent, BeltSlot, out _) && _inventory.TryEquip(ent, srd, BeltSlot, silent: true))
            return;
        // With no free hand it lies at its feet until it fetches it for a rebuild.
        _hands.TryPickupAnyHand(ent, srd, checkActionBlocker: false, animate: false);
    }

    /// <summary>Breaks the way round by open space failed for, and until when no hand tries it again.</summary>
    private readonly Dictionary<EntityCoordinates, TimeSpan> _outsideFailed = new();

    /// <summary>How close to the airlock counts as at it, to step out through it.</summary>
    private const float ExitReach = 1.3f;

    /// <summary>How many more tiles past the tile outside the airlock it flies before turning for the break.</summary>
    private const float ExitDistance = 2f;

    private static readonly Vector2i[] OutsideSides = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    /// <summary>
    /// The way to a break no path aboard reaches: out through the hull airlock nearest it to the open tile beside it.
    /// Only for a hand with a jetpack who fights nobody, and not again soon where it failed.
    /// </summary>
    private bool OutsideRoute(EntityUid mob, EntityUid grid, EntityCoordinates hole, out EntityCoordinates stand,
        out EntityCoordinates door, out EntityCoordinates beyond)
    {
        stand = door = beyond = default;
        if (_outsideFailed.TryGetValue(hole, out var until) && _timing.CurTime < until || !HasJetpack(mob)
            || Engaging(mob) || !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var tile = _maps.TileIndicesFor(grid, map, hole);
        var found = false;
        foreach (var side in OutsideSides)
        {
            var at = tile + side;
            if (_maps.TryGetTileRef(grid, map, at, out var tileRef) && !tileRef.Tile.IsEmpty)
                continue;

            stand = _maps.GridTileToLocal(grid, map, at);
            found = true;
            break;
        }

        return found && _navigation.TryHullEntry(grid, _transform.ToMapCoordinates(stand).Position, out door, out beyond);
    }

    /// <summary>The leg of an outside break it is on: to the airlock, out past it, then to the tile beside the break.</summary>
    private EntityCoordinates OutsideLeg(EntityUid mob, Job job, EntityCoordinates stand)
    {
        if (Transform(mob).GridUid != job.Grid || job.Exit is not { } door || job.ExitOutside is not { } beyond)
            return Transform(mob).GridUid == null ? _navigation.OpenSpaceStep(mob, job.Grid, stand) : _navigation.InOpenSpace(stand);

        if (!_transform.InRange(Transform(mob).Coordinates, door, ExitReach))
            return door;

        // Aimed well past the tile outside the airlock: that tile is within reach of the airlock, so a walk to it
        // would end with it still aboard.
        return _navigation.InOpenSpace(beyond.Offset((beyond.Position - door.Position) * ExitDistance));
    }

    /// <summary>Whether it wears a jetpack, on its back or in suit storage.</summary>
    private bool HasJetpack(EntityUid mob)
    {
        return _inventory.TryGetSlotEntity(mob, "suitstorage", out var stored) && HasComp<JetpackComponent>(stored)
               || _inventory.TryGetSlotEntity(mob, "back", out var back) && HasComp<JetpackComponent>(back);
    }

    /// <summary>Whether it fights a hostile it can see. Short of that a repair goes on through a fight.</summary>
    private bool Engaging(EntityUid mob)
    {
        return _weapons.HasLiveThreat(mob) && _senses.Sense(mob) is { HostileVisible: true };
    }

    /// <summary>Whether it is on a repair and sees no hostile, so it keeps at it rather than hunt or cover.</summary>
    public bool RepairsThrough(EntityUid mob)
    {
        return _jobs.TryGetValue(mob, out var job) && job.Kind == WGCrewObjectiveKind.Repair && !job.Failed
            && !Engaging(mob);
    }

    /// <summary>
    /// The SRD it would rebuild with, by the need layer: its own, else the nearest aboard with charges that no other
    /// crewman is using, lying loose, in a locker or bag, or on one who fell. With fetch off, only its own.
    /// </summary>
    private EntityUid? Srd(EntityUid mob, bool fetch = true)
    {
        return _needs.TryMeet(mob, RebuildNeed, null, out var met, fetch,
            item => ToolTaken(item, mob) || _mobJobs.Avoids(mob, item))
            ? met.Item
            : null;
    }

    /// <summary>For the trace: the nearest SRD on the grid that <see cref="Srd"/> passed over, and why.</summary>
    private string SrdDetail(EntityUid mob, EntityUid grid)
    {
        var from = _transform.GetMapCoordinates(mob);
        EntityUid? nearest = null;
        var best = float.MaxValue;
        var query = EntityQueryEnumerator<ShipRepairToolComponent, TransformComponent>();
        while (query.MoveNext(out var srd, out _, out var xform))
        {
            var at = _transform.GetMapCoordinates(srd);
            if (xform.GridUid != grid || at.MapId != from.MapId)
                continue;
            var distance = (at.Position - from.Position).LengthSquared();
            if (distance >= best)
                continue;
            best = distance;
            nearest = srd;
        }

        if (nearest is not { } found)
            return "no SRD on the grid";

        var holder = _containers.TryGetOuterContainer(found, Transform(found), out var container)
            ? $"{GetNetEntity(container.Owner).Id} ({(_board.Fit(container.Owner) ? "up" : "down")})"
            : "the deck";
        var why = HasComp<MobStateComponent>(found) ? "built into a body"
            : _charges.IsEmpty(found) ? "no charges"
            : _items.IsCarried(mob, found) ? "his own"
            : !_items.IsFree(mob, found) ? "not free"
            : ToolTaken(found, mob) ? "claimed"
            : _mobJobs.Avoids(mob, found) ? "avoided"
            : "usable";
        return $"nearest SRD {GetNetEntity(found).Id} on {holder}, {MathF.Sqrt(best):0.0} tiles, {why}";
    }

    /// <summary>Whether another crewman is fetching or using the tool for a job, or carrying it off.</summary>
    private bool ToolTaken(EntityUid item, EntityUid mob)
    {
        if (_errands.Claimant(item, MobClaimPurpose.Transport) is { } claimant && claimant != mob)
            return true;
        foreach (var (worker, job) in _jobs)
        {
            if (worker != mob && job.Tool == item)
                return true;
        }

        return false;
    }

    /// <summary>Whether a rebuild's SRD lies away from it, so it fetches it first.</summary>
    private bool SrdAway(EntityUid mob, Job job)
    {
        return job.SrdCoordinates != null && job.Tool is { } srd && !_items.IsCarried(mob, srd);
    }

    /// <summary>Puts the SRD in its active hand, out of its kit or wherever it lies, a hand freed first.</summary>
    private bool DrawSrd(EntityUid mob, EntityUid srd)
    {
        return _items.TryTake(mob, srd) && _hands.TrySelect(mob, srd);
    }

    /// <summary>Puts a held SRD back in its bag or on its belt. With no room it keeps it in hand.</summary>
    private void StowSrd(EntityUid mob, EntityUid srd)
    {
        if (!_hands.IsHolding(mob, srd, out _) || _mobInventory.TakeInto(mob, srd)
            || _inventory.TryGetSlotEntity(mob, BeltSlot, out _) || !_inventory.CanEquip(mob, srd, BeltSlot, out _))
            return;
        _mobInventory.Unstow(srd);
        _inventory.TryEquip(mob, srd, BeltSlot, silent: true, force: true);
    }

    /// <summary>
    /// Missing snapshot tiles and structures this SRD can rebuild with the charges it has, by the normal SRD
    /// interaction. <paramref name="only"/> rechecks one of them. A part it lacks the charges for sets
    /// <see cref="_srdShort"/>, so the break is kept and looked at again once the SRD recharges.
    /// </summary>
    private IEnumerable<EntityCoordinates?> MissingStructure(EntityUid grid, EntityUid srd, EntityCoordinates? only = null)
    {
        if (!TryComp<ShipRepairDataComponent>(grid, out var data) || !TryComp<MapGridComponent>(grid, out var map)
            || !TryComp<ShipRepairToolComponent>(srd, out var tool)
            || TryComp<ShipRepairRestrictComponent>(grid, out var restriction)
                && _whitelist.IsWhitelistFail(restriction.ToolWhitelist, srd))
            yield break;
        Vector2i? onlyTile = only is { } wanted
            ? new Vector2i((int) MathF.Floor(wanted.Position.X), (int) MathF.Floor(wanted.Position.Y))
            : null;
        _srdShort = false;
        var tileShort = tool.EnableTileRepair && _charges.HasInsufficientCharges(srd, tool.TileRepairCost);
        var tiles = tool.EnableTileRepair && !tileShort;
        foreach (var (chunkIndex, chunk) in data.Chunks)
        {
            if (onlyTile is not { } single
                || chunkIndex == new Vector2i(FloorDiv(single.X, data.ChunkSize), FloorDiv(single.Y, data.ChunkSize)))
            {
                for (var y = 0; y < data.ChunkSize; y++)
                for (var x = 0; x < data.ChunkSize; x++)
                {
                    var stored = chunk.Tiles[x + y * data.ChunkSize];
                    var tile = chunkIndex * data.ChunkSize + new Vector2i(x, y);
                    if (onlyTile is { } expected && tile != expected)
                        continue;
                    if (stored == 0 || _maps.GetTileRef(grid, map, tile).Tile.TypeId == stored)
                        continue;
                    if (tileShort)
                        _srdShort = true;
                    if (tiles)
                        yield return new EntityCoordinates(grid, new Vector2(tile.X + 0.5f, tile.Y + 0.5f));
                }
            }
            foreach (var spec in chunk.Entities.Values)
            {
                if (only is { } at && spec.LocalPosition != at.Position)
                    continue;
                if (!tool.EnableEntityRepair || !_prototypes.TryIndex(data.EntityPalette[spec.ProtoIndex], out var prototype)
                    || !prototype.TryComp<ShipRepairableComponent>(out var repairable, Factory)
                    || prototype.TryComp<ShipRepairableRestrictComponent>(out var restricted, Factory)
                        && _whitelist.IsWhitelistFail(restricted.ToolWhitelist, srd))
                    continue;
                if (spec.OriginalEntity is { } original && TryGetEntity(original, out var entity)
                    && entity is { } uid && !TerminatingOrDeleted(uid))
                    continue;
                if (_charges.HasInsufficientCharges(srd, repairable.RepairCost))
                {
                    _srdShort = true;
                    continue;
                }

                yield return new EntityCoordinates(grid, spec.LocalPosition);
            }
        }
    }

    private static int FloorDiv(int value, int divisor) => (int) MathF.Floor(value / (float) divisor);
}

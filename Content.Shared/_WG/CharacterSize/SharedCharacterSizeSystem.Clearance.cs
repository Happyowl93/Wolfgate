using System.Linq;
using System.Numerics;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.NpcCrew;
using Content.Shared._WG.Roofs;
using Content.Shared.Buckle.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Popups;
using Robust.Shared.GameStates;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared._WG.CharacterSize;

/// <summary>Furniture designed for large occupants.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WGReinforcedFurnitureComponent : Component;

/// <summary>Ordinary seating that can take longer to settle into.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WGCloseSeatComponent : Component
{
    /// <summary>Maximum occupant mass for a fragile seat. Zero leaves it unrestricted.</summary>
    [DataField]
    public float MassLimit;
}

/// <summary>Voluntary ducking takes effect only while under a low ceiling.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class WGStoopingComponent : Component;

/// <summary>A sprint into a doorway that is too low for the upright character.</summary>
[ByRefEvent]
public readonly record struct WGHeadBumpEvent;

public sealed partial class SharedCharacterSizeSystem
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private WGEnclosureSystem _rooms = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    /// <summary>Reject an overloaded seat before the buckle system releases the current one.</summary>
    public bool CanSit(EntityUid occupant, EntityUid seat, EntityUid? user, bool popup)
    {
        if (!TryComp<WGCloseSeatComponent>(seat, out var limit) || limit.MassLimit <= 0f
            || HasComp<WGReinforcedFurnitureComponent>(seat) || !_cfg.GetCVar(CharacterSizeCVars.Clearance)
            || !TryComp<PhysicsComponent>(occupant, out var body) || body.FixturesMass <= limit.MassLimit)
            return true;

        if (popup && user is { } actor)
            _popup.PopupClient(Loc.GetString("wg-size-fragile"), seat, actor);
        return false;
    }

    /// <summary>Compare the target and examiner even when only the examiner has a custom size.</summary>
    public void Examine(ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var target = _shape.Metrics(args.Examined);
        if (target.Category != SizeCategory.Average)
            args.PushText(Loc.GetString("wg-size-examine", ("build", _shape.BuildName(target.Category))));

        if (args.Examiner != args.Examined && HasComp<HumanoidAppearanceComponent>(args.Examiner)
            && target.HeightDescription(_shape.Metrics(args.Examiner)) is { } description)
            args.PushText(Loc.GetString(description));
    }

    /// <summary>New height costs apply under a roof only. Bulk costs are independent of location.</summary>
    public float IndoorPenalty(EntityUid uid)
    {
        var penalty = _shape.Metrics(uid).HeadroomPenalty;
        return penalty > 0 && _cfg.GetCVar(CharacterSizeCVars.Clearance) && _rooms.Indoors(uid) ? penalty : 0f;
    }

    /// <summary>Standing up under a low ceiling takes extra care even for a light body.</summary>
    public float StandEffort(EntityUid uid) => Motion(uid).Effort + 0.25f * IndoorPenalty(uid);

    /// <summary>Medical beds and oversized furniture always grant full rest.</summary>
    public float RestFactor(EntityUid uid, EntityUid bed)
    {
        var penalty = IndoorPenalty(uid);
        if (penalty == 0f || HasComp<WGReinforcedFurnitureComponent>(bed) || HasComp<WGMedicalBedComponent>(bed)
            || MetaData(bed).EntityPrototype is not { } prototype)
            return 1f;

        // HealOnBuckle also runs on stasis machines, chairs and nests.
        return _prototypes.EnumerateParents(prototype, includeSelf: true).Any(p => p.ID == "Bed")
            ? 1f - 0.3f * penalty : 1f;
    }

    /// <summary>Account for the exposed part of a passenger without changing either body's measurements.</summary>
    public CharacterSizeMetrics ClearanceSize(EntityUid uid)
    {
        var size = _shape.Metrics(uid);
        if (HasComp<WGShoulderRideComponent>(uid) && TryComp<StrapComponent>(uid, out var strap))
        {
            foreach (var passenger in strap.BuckledEntities)
                return size with { Height = size.Height + 0.4f * _shape.Metrics(passenger).Height };
        }

        return size;
    }

    /// <summary>Only voluntary movement under a roof slows down. Thresholds border an enclosed room.</summary>
    public void ApplyClearance(EntityUid uid, TransformComponent xform, ref Vector2 wish, bool sprinting)
    {
        if (wish == Vector2.Zero || (!HasComp<BodyRigShapeComponent>(uid) && !HasComp<WGShoulderRideComponent>(uid))
            || !_cfg.GetCVar(CharacterSizeCVars.Clearance) || xform.GridUid is not { } grid)
            return;

        var size = ClearanceSize(uid);
        var prone = _standing.IsDown(uid);
        var penalty = prone ? 0f : size.HeadroomPenalty;
        if ((penalty == 0f && size.Width < 1.4f) || !TryComp<MapGridComponent>(grid, out var map))
            return;

        var tile = _map.TileIndicesFor(grid, map, xform.Coordinates);
        var door = size.Squeeze(prone) > 0f && IsDoor(grid, map, tile);
        if (!_rooms.Indoors((grid, map), tile) && (!door || !BordersRoom((grid, map), tile)))
            return;

        var stooping = penalty > 0 && HasComp<WGStoopingComponent>(uid);
        if (!prone)
            wish *= stooping ? 0.85f : size.IndoorSpeed;
        if (!door)
            return;

        var local = (-_transform.GetWorldRotation(grid)).RotateVec(wish);
        var across = Math.Abs(local.X) > Math.Abs(local.Y) ? new Vector2i(0, 1) : new Vector2i(1, 0);
        var wide = IsDoor(grid, map, tile + across) || IsDoor(grid, map, tile - across);
        var delay = size.Squeeze(prone || stooping, wide);
        if (sprinting && !prone && !stooping && size.Height >= 1.4f)
        {
            delay += 0.2f;
            var bump = new WGHeadBumpEvent();
            RaiseLocalEvent(uid, ref bump);
        }

        wish /= 1f + wish.Length() * delay;
    }

    private bool BordersRoom(Entity<MapGridComponent> grid, Vector2i tile)
    {
        return _rooms.Indoors(grid, tile + new Vector2i(1, 0)) || _rooms.Indoors(grid, tile - new Vector2i(1, 0))
            || _rooms.Indoors(grid, tile + new Vector2i(0, 1)) || _rooms.Indoors(grid, tile - new Vector2i(0, 1));
    }

    private bool IsDoor(EntityUid grid, MapGridComponent map, Vector2i tile)
    {
        foreach (var item in _map.GetAnchoredEntities(grid, map, tile))
        {
            if (TryComp<DoorComponent>(item, out var door) && door.State is DoorState.Open or DoorState.Opening)
                return true;
        }

        return false;
    }

    /// <summary>Time to settle into a close-fitting seat. Medical straps and assisted transfers stay immediate.</summary>
    public float SeatDelay(EntityUid user, EntityUid seat)
    {
        if (!HasComp<WGCloseSeatComponent>(seat) || HasComp<WGReinforcedFurnitureComponent>(seat)
            || !_cfg.GetCVar(CharacterSizeCVars.Clearance))
            return 0f;

        return _shape.Metrics(user).SeatDelay;
    }
}

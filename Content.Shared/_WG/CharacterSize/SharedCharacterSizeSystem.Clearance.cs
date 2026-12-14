using System.Numerics;
using Content.Shared._WG.BodyRig;
using Content.Shared.Buckle.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Popups;
using Robust.Shared.GameStates;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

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

public sealed partial class SharedCharacterSizeSystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private void OnStrap(Entity<WGCloseSeatComponent> ent, ref StrapAttemptEvent args)
    {
        if (ent.Comp.MassLimit <= 0f || HasComp<WGReinforcedFurnitureComponent>(ent)
            || !_cfg.GetCVar(CharacterSizeCVars.Clearance)
            || !TryComp<PhysicsComponent>(args.Buckle, out var body) || body.FixturesMass <= ent.Comp.MassLimit)
            return;

        args.Cancelled = true;
        if (args.Popup && args.User is { } user)
            _popup.PopupClient(Loc.GetString("wg-size-fragile"), ent, user);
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

    /// <summary>Slow only voluntary movement on a narrow threshold. A drag or stretcher can always pass.</summary>
    public void CrossDoor(EntityUid uid, TransformComponent xform, ref Vector2 wish)
    {
        if (wish == Vector2.Zero || !TryComp<BodyRigShapeComponent>(uid, out var shape)
            || !_cfg.GetCVar(CharacterSizeCVars.Clearance) || xform.GridUid is not { } grid)
            return;

        var delay = shape.Metrics.Squeeze(_standing.IsDown(uid));
        if (delay == 0f || !TryComp<MapGridComponent>(grid, out var map))
            return;

        var tile = _map.TileIndicesFor(grid, map, xform.Coordinates);
        if (!IsDoor(grid, map, tile))
            return;

        var across = Math.Abs(wish.X) > Math.Abs(wish.Y) ? new Vector2i(0, 1) : new Vector2i(1, 0);
        if (IsDoor(grid, map, tile + across) || IsDoor(grid, map, tile - across))
            return;

        wish /= 1f + wish.Length() * delay;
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

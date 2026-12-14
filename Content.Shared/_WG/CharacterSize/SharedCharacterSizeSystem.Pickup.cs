using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Placeable;
using Robust.Shared.Map.Components;
using Robust.Shared.Serialization;

namespace Content.Shared._WG.CharacterSize;

/// <summary>Preserve the distinction between an active-hand click and the pickup verb.</summary>
[Serializable, NetSerializable]
public sealed partial class WGBendToPickupEvent : SimpleDoAfterEvent
{
    /// <summary>The context menu can use either hand.</summary>
    [DataField]
    public bool AnyHand;
}

public sealed partial class SharedCharacterSizeSystem
{
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;

    /// <summary>Only direct pickups from the floor require bending. Other transfers stay synchronous.</summary>
    public bool BendToPickup(EntityUid user, EntityUid item, bool anyHand = false)
    {
        var penalty = IndoorPenalty(user);
        if (penalty == 0f || _standing.IsDown(user) || !OnFloor(item)
            || !_hands.CanPickupAnyHand(user, item))
            return false;

        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, 0.1f + 0.25f * penalty,
            new WGBendToPickupEvent { AnyHand = anyHand }, item, item)
        {
            NeedHand = true,
            BreakOnMove = true,
            MultiplyDelay = false,
        });
        return true;
    }

    private bool OnFloor(EntityUid item)
    {
        var xform = Transform(item);
        if (xform.Anchored || xform.GridUid is not { } grid || xform.ParentUid != grid
            || !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var tile = _map.TileIndicesFor(grid, map, xform.Coordinates);
        foreach (var anchored in _map.GetAnchoredEntities(grid, map, tile))
        {
            if (HasComp<PlaceableSurfaceComponent>(anchored))
                return false;
        }

        return true;
    }

    private void OnPickup(Entity<ItemComponent> item, ref WGBendToPickupEvent args)
    {
        if (args.Cancelled || args.Handled || !OnFloor(item)
            || !_interaction.InRangeUnobstructed(args.User, item.Owner))
            return;

        args.Handled = args.AnyHand
            ? _hands.TryPickupAnyHand(args.User, item)
            : _hands.TryPickup(args.User, item, animateUser: false);
    }
}

using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.Hands.Systems;
using Content.Shared.ActionBlocker;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Throws the held item at the hostile unless an ally, close wall or venting window is in the way, or the blast
/// would reach the mob or an ally. A blocked throw puts the item away.
/// </summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobThrowItemOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    private ActionBlockerSystem _actionBlocker = default!;
    private HandsSystem _hands = default!;
    private SharedContainerSystem _container = default!;
    private SharedInteractionSystem _interaction = default!;
    private SharedPhysicsSystem _physics = default!;
    private SharedTransformSystem _transform = default!;
    private MobInventorySystem _inventory = default!;
    private MobItemUseSystem _items = default!;
    private MobBarkSystem _bark = default!;
    private MobSensesSystem _senses = default!;
    private MobWindowCareSystem _windowCare = default!;

    /// <summary>How fast a thrown item is taken to fly when checking whether an ally will step into its path.</summary>
    private const float ThrowSpeed = 10f;

    /// <summary>Blackboard key of the item to throw.</summary>
    [DataField]
    public string Key = "Item";

    /// <summary>Uses the item in hand once the throw is clear, so a grenade is never primed and then kept.</summary>
    [DataField]
    public bool Prime;

    /// <summary>A wall this close on the throw line stops the throw, so the item never lands at the mob's feet.</summary>
    [DataField]
    public float MinClear = 5f;

    /// <summary>A primed item isn't thrown when the mob or an ally is this close to where it lands.</summary>
    [DataField]
    public float BlastRadius = 4f;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _actionBlocker = sysManager.GetEntitySystem<ActionBlockerSystem>();
        _container = sysManager.GetEntitySystem<SharedContainerSystem>();
        _interaction = sysManager.GetEntitySystem<SharedInteractionSystem>();
        _hands = sysManager.GetEntitySystem<HandsSystem>();
        _physics = sysManager.GetEntitySystem<SharedPhysicsSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
        _items = sysManager.GetEntitySystem<MobItemUseSystem>();
        _bark = sysManager.GetEntitySystem<MobBarkSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
        _windowCare = sysManager.GetEntitySystem<MobWindowCareSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>(Key, out var item, _entManager)
            || !_hands.IsHolding(owner, item, out var hand)
            || !_entManager.TryGetComponent<MobSensesComponent>(owner, out var senses)
            || !_entManager.TryGetComponent<HandsComponent>(owner, out var hands))
            return HTNOperatorStatus.Failed;

        _hands.TrySetActiveHand(owner, hand.Name);
        if (_hands.GetActiveItem(owner) != item)
            return HTNOperatorStatus.Failed;

        var target = senses.HostileVisible ? senses.HostilePosition : senses.LastSeenPosition;
        if (target.MapId == MapId.Nullspace)
            return HTNOperatorStatus.Failed;

        var from = _transform.GetMapCoordinates(owner);
        var landing = Landing(from, target, hands.ThrowRange);
        if (WallClose(owner, from, target)
            || _windowCare.Cares(owner) && _windowCare.VentingWindowNearThrow(owner, from, target)
            || _senses.AllyInFireLine(owner,
                from,
                target,
                _entManager.GetComponentOrNull<MobAimComponent>(owner),
                ThrowSpeed)
            || Prime && _senses.FriendlyNear(owner, landing, BlastRadius)
            || _container.IsEntityInContainer(owner)
            || !_actionBlocker.CanThrow(owner, item))
            return Hold(owner, item);

        // Priming waits for a throw that can't then fail on the hand's cooldown.
        if (_timing.CurTime < hands.NextThrowTime)
            return HTNOperatorStatus.Continuing;

        if (Prime && !_interaction.UseInHandInteraction(owner, item))
            return Hold(owner, item);

        _bark.TryBark(owner, MobBarkKind.Grenade);
        if (_hands.ThrowHeldItem(owner, _transform.ToCoordinates(target)))
        {
            if (senses.Hostile is { } hostile)
                _items.MarkThrown(owner, hostile);

            return HTNOperatorStatus.Finished;
        }

        _items.Reject(owner, item);
        return HTNOperatorStatus.Failed;
    }

    /// <summary>Puts the item away and skips it a while, so the branch doesn't pick the same blocked throw again.</summary>
    private HTNOperatorStatus Hold(EntityUid owner, EntityUid item)
    {
        _inventory.StowHeld(owner, item);
        _items.Reject(owner, item);
        return HTNOperatorStatus.Failed;
    }

    /// <summary>Where a throw at the target lands, cut short by the mob's throw range.</summary>
    private static MapCoordinates Landing(MapCoordinates from, MapCoordinates target, float range)
    {
        var offset = target.Position - from.Position;
        var length = offset.Length();
        return length <= range || length < 0.01f
            ? target
            : new MapCoordinates(from.Position + offset / length * range, from.MapId);
    }

    /// <summary>Whether a wall stands on the throw line within <see cref="MinClear"/> of the mob.</summary>
    private bool WallClose(EntityUid owner, MapCoordinates from, MapCoordinates target)
    {
        var offset = target.Position - from.Position;
        var length = offset.Length();
        if (target.MapId != from.MapId || length < 0.01f)
            return false;

        var ray = new CollisionRay(from.Position, offset / length, (int) CollisionGroup.ItemMask);
        foreach (var _ in _physics.IntersectRay(from.MapId, ray, MathF.Min(length, MinClear), owner, true))
        {
            return true;
        }

        return false;
    }
}

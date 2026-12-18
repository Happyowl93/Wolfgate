using System.Numerics;
using Content.Server.Parallax;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._WG.Liquids;
using Content.Shared.Buckle.Components;
using Content.Shared.Gravity;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Inventory.Events;
using Content.Shared.Mobs;
using Content.Shared.Movement.Components;
using Content.Shared.Tag;
using Content.Shared.Throwing;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;

namespace Content.Server._WG.Liquids;

/// <summary>Loose objects with this component float on the surface of an ocean.</summary>
[RegisterComponent]
public sealed partial class WGBuoyantComponent : Component
{
    /// <summary>Optional bottle reservoir. Only closed containers with trapped air float.</summary>
    [DataField] public string? Reservoir;
    internal bool LiftBag;
}

public sealed partial class WGOceanSystem
{
    [Dependency] private OpenableSystem _caps = default!;
    [Dependency] private SharedSolutionContainerSystem _bottles = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private TagSystem _tags = default!;
    private readonly HashSet<Entity<PhysicsComponent>> _nearbyBodies = new();
    private HashSet<EntityUid> _pendingSinks = new();
    private HashSet<EntityUid> _checkingSinks = new();

    private void InitializeSinking()
    {
        SubscribeLocalEvent<TagComponent, AnchorStateChangedEvent>(OnBridgeChanged);
        SubscribeLocalEvent<WGBuoyantComponent, SolutionContainerChangedEvent>((Entity<WGBuoyantComponent> ent, ref SolutionContainerChangedEvent args) =>
        {
            if (args.SolutionId == ent.Comp.Reservoir && HasComp<WGOceanLayerComponent>(Transform(ent).ParentUid))
                _pendingSinks.Add(ent.Owner);
        });
        SubscribeLocalEvent<WGBuoyantComponent, OpenableOpenedEvent>((Entity<WGBuoyantComponent> ent, ref OpenableOpenedEvent args) =>
            _pendingSinks.Add(ent.Owner));
        SubscribeLocalEvent<DidUnequipEvent>(ev =>
        {
            if (HasComp<WGSwimGearComponent>(ev.Equipment))
                _pendingSinks.Add(ev.Equipee);
        });
        SubscribeLocalEvent<WGBuoyantComponent, ComponentShutdown>(OnBuoyancyLost);
        SubscribeLocalEvent<PhysicsComponent, MoveEvent>(OnBodyMoved);
        SubscribeLocalEvent<PhysicsComponent, MapInitEvent>(OnContactChanged, after: new[] { typeof(BiomeSystem) });
        SubscribeLocalEvent<PhysicsComponent, StopThrowEvent>(OnContactChanged);
        SubscribeLocalEvent<PhysicsComponent, PhysicsBodyStatusChangedEvent>(OnContactChanged);
        SubscribeLocalEvent<PhysicsComponent, PhysicsBodyTypeChangedEvent>(OnContactChanged);
        SubscribeLocalEvent<PhysicsComponent, WeightlessnessChangedEvent>(OnContactChanged);
        SubscribeLocalEvent<PhysicsComponent, MobStateChangedEvent>(OnContactChanged);
    }

    /// <summary>A stationary object needs a new contact check when the deck under it disappears.</summary>
    private void OnBridgeChanged(Entity<TagComponent> ent, ref AnchorStateChangedEvent args)
    {
        var xform = args.Transform;
        if (xform.GridUid is not { } grid || !TryComp<WGOceanLayerComponent>(grid, out var sea) ||
            sea.Submerged || !_tags.HasTag(ent.Comp, "Catwalk") || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return;

        _water.RefreshTile((grid, mapGrid), xform.LocalPosition.Floored());
        if (args.Anchored)
            return;

        QueueUnsupported(xform.Coordinates, grid);
    }

    private void QueueUnsupported(EntityCoordinates coordinates, EntityUid grid)
    {
        _lookup.GetEntitiesInRange(coordinates, 0.8f, _nearbyBodies, LookupFlags.Uncontained);
        foreach (var body in _nearbyBodies)
            QueueSink(body, grid);
        _nearbyBodies.Clear();
    }

    private bool Floats(EntityUid uid)
    {
        if (!TryComp<WGBuoyantComponent>(uid, out var item))
            return _water.Supported(uid);
        return item.Reservoir is not { } name || _caps.IsClosed(uid) &&
            _bottles.TryGetSolution(uid, name, out _, out var mix) && mix.Volume < mix.MaxVolume * 0.5f;
    }

    private void OnBuoyancyLost(Entity<WGBuoyantComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent.Owner))
            _pendingSinks.Add(ent.Owner);
    }

    private void OnBodyMoved(Entity<PhysicsComponent> ent, ref MoveEvent args)
    {
        if (args.OldPosition.EntityId != args.NewPosition.EntityId ||
            args.OldPosition.Position.Floored() != args.NewPosition.Position.Floored())
            QueueSink(ent, args.NewPosition.EntityId);
    }

    private void OnContactChanged<T>(Entity<PhysicsComponent> ent, ref T args) =>
        QueueSink(ent, Transform(ent).ParentUid);

    private void QueueSink(Entity<PhysicsComponent> ent, EntityUid parent)
    {
        if (ent.Comp.BodyType is BodyType.Dynamic or BodyType.KinematicController &&
            TryComp<WGOceanLayerComponent>(parent, out var sea) && !sea.Submerged)
            _pendingSinks.Add(ent.Owner);
    }

    /// <summary>Finish throws, pickups and reparenting before testing support. A transfer can itself move other bodies.</summary>
    private void UpdateSinking()
    {
        if (_pendingSinks.Count == 0)
            return;

        (_pendingSinks, _checkingSinks) = (_checkingSinks, _pendingSinks);
        foreach (var uid in _checkingSinks)
        {
            if (TerminatingOrDeleted(uid) || !TryComp<PhysicsComponent>(uid, out var body) ||
                body.BodyType is not (BodyType.Dynamic or BodyType.KinematicController) ||
                HasComp<MapGridComponent>(uid) || Floats(uid) ||
                HasComp<ThrownItemComponent>(uid) || HasComp<InputMoverComponent>(uid) && _mobs.IsAlive(uid) ||
                TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled ||
                TryComp<CEZPhysicsComponent>(uid, out var z) && !z.Fallable)
                continue;

            var xform = Transform(uid);
            if (xform.Anchored || !TryComp<WGOceanLayerComponent>(xform.ParentUid, out var sea) || sea.Submerged ||
                _water.Contact(uid) is not { Infinite: true, Depth: >= WGSwimming.MinimumDepth } ||
                !CanLand(xform, sea.Other, false, singleTile: true) || !_levels.TryMove(uid, -1))
                continue;

            if (z != null)
            {
                _levels.SetZPosition(uid, 0);
                _levels.SetZVelocity(uid, 0);
            }
            _physics.SetLinearVelocity(uid, Vector2.Zero, body: body);
            _physics.SetAngularVelocity(uid, 0f, body: body);
        }
        _checkingSinks.Clear();
    }
}

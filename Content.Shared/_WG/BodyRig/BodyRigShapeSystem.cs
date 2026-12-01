using System.Numerics;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Physics;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Events;

namespace Content.Shared._WG.BodyRig;

/// <summary>
/// Closes the slots a custom body has nothing to wear on, and keeps the larger circle a large one is hit in from
/// getting in its way.
/// </summary>
public sealed partial class BodyRigShapeSystem : EntitySystem
{
    /// <summary>The fixture that moves a mob.</summary>
    public const string BodyFixture = "fix1";

    /// <summary>The fixture a body larger than that is hit in. It is hit by what hits mobs, and blocks nothing.</summary>
    public const string HitFixture = "wgBodyRigHit";

    public const int HitLayer = (int) CollisionGroup.MobLayer;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BodyRigShapeComponent, IsEquippingAttemptEvent>(OnEquipAttempt);
        SubscribeLocalEvent<BodyRigShapeComponent, PreventCollideEvent>(OnPreventCollide);
    }

    private void OnEquipAttempt(Entity<BodyRigShapeComponent> ent, ref IsEquippingAttemptEvent args)
    {
        if (args.EquipTarget != ent.Owner || (ent.Comp.Closed & args.SlotFlags) == 0)
            return;

        args.Reason = "wg-body-rig-slot-closed";
        args.Cancel();
    }

    /// <summary>Some systems give every fixture of a mob a mask, such as space wind; this one still blocks nothing.</summary>
    private void OnPreventCollide(Entity<BodyRigShapeComponent> ent, ref PreventCollideEvent args)
    {
        if ((args.OtherFixture.CollisionMask & HitLayer) == 0
            && TryComp<FixturesComponent>(ent, out var fixtures)
            && fixtures.Fixtures.TryGetValue(HitFixture, out var hit)
            && hit == args.OurFixture)
        {
            args.Cancelled = true;
        }
    }

    /// <summary>Whether a body was made with nothing to wear this slot on.</summary>
    public bool IsClosed(EntityUid uid, SlotFlags slot)
    {
        return (CompOrNull<BodyRigShapeComponent>(uid)?.Closed & slot) > 0;
    }

    /// <summary>The room a body takes up, for what it has to fit into: that of the fixture that moves it.</summary>
    public Box2 Bounds(EntityUid uid, Box2 bounds)
    {
        return HasComp<BodyRigShapeComponent>(uid)
               && TryComp<FixturesComponent>(uid, out var fixtures)
               && fixtures.Fixtures.TryGetValue(BodyFixture, out var body)
               && body.Shape is PhysShapeCircle circle
            ? Box2.CenteredAround(bounds.Center, new Vector2(circle.Radius * 2))
            : bounds;
    }
}

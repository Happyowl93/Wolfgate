using System.Numerics;
using Content.Shared._WG.Liquids;
using Content.Shared._WG.Xenonids;
using Content.Shared._WG.Xenonids.Acid;
using Content.Shared._WG.Xenonids.Projectile;
using Content.Shared._WG.Xenonids.Projectile.Spit.Charge;
using Content.Shared.Projectiles;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Server._WG.Liquids;

/// <summary>Cosmetic impact only. The xenonid ability owns all corrosion and removal.</summary>
[RegisterComponent]
public sealed partial class WGSpitSplashComponent : Component;

public sealed partial class WGCoatingSystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly Color Spit = Color.FromHex("#ADFA43");

    private void InitializeSpit()
    {
        SubscribeLocalEvent<WGSpitSplashComponent, ProjectileHitEvent>(OnSpit, after: [typeof(XenoProjectileSystem)]);
        TrackAcid<WGMachineAcidComponent>();
        TrackAcid<UserAcidedComponent>();
        TrackAcid<TimedCorrodingComponent>();
        TrackAcid<DamageableCorrodingComponent>();
    }

    private bool XenoAcid(EntityUid uid) => HasComp<UserAcidedComponent>(uid) ||
        HasComp<WGMachineAcidComponent>(uid) || HasComp<TimedCorrodingComponent>(uid) ||
        HasComp<DamageableCorrodingComponent>(uid);

    /// <summary>Lifetime follows the ability, including extensions, wipes and early removal.</summary>
    private void TrackAcid<T>() where T : Component
    {
        SubscribeLocalEvent<T, ComponentStartup>((Entity<T> ent, ref ComponentStartup ev) =>
        {
            if (CanCoat(ent))
                Show(ent, new WGStain(Spit, WGFinish.Acid, 0.85f, _random.NextFloat(1, 100), TimeSpan.MaxValue));
        });
        SubscribeLocalEvent<T, ComponentShutdown>((Entity<T> ent, ref ComponentShutdown ev) =>
        {
            if (!TerminatingOrDeleted(ent.Owner))
                Show(ent, SurfaceMark(Surface(ent)));
        });
    }

    private void OnSpit(Entity<WGSpitSplashComponent> shot, ref ProjectileHitEvent hit)
    {
        var uid = hit.Target;
        if (hit.Handled || TerminatingOrDeleted(uid) || HasComp<XenoComponent>(uid) || !CanCoat(uid))
            return;

        var xf = Transform(uid);
        if (xf.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return;
        var origin = _map.WorldToLocal(grid, map, _transform.GetWorldPosition(xf));
        var incoming = CompOrNull<PhysicsComponent>(shot.Owner)?.LinearVelocity ?? Vector2.Zero;
        var side = incoming.LengthSquared() > 0.001f
            ? (-_transform.GetWorldRotation(grid)).RotateVec(-incoming.Normalized())
            : Vector2.UnitY;
        if (xf.Anchored)
        {
            origin += side * 0.48f;
            if (!XenoAcid(uid) && !HasComp<WGAcidFilmComponent>(uid))
            {
                Stain(uid, Spit, WGFinish.Spatter, 0.65f);
                Face(uid, side);
            }
        }
        else if (!XenoAcid(uid))
            Stain(uid, Spit, WGFinish.Spatter, 0.36f);

        RaiseNetworkEvent(new WGSplashEvent
        {
            Grid = GetNetEntity(grid),
            Origin = origin,
            Ends = new[] { origin + side * 0.55f },
            Tint = Spit,
            Mist = true,
        }, Filter.Pvs(uid));
    }
}

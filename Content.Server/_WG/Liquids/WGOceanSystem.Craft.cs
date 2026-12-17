using System.Numerics;
using Content.Server._CE.ZLevels.Core;
using Content.Shared.Buckle.Components;
using Content.Shared.Examine;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Parallax.Biomes;
using Content.Shared.Verbs;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Server._WG.Liquids;

/// <summary>A marine grid with a single pilot seat and a fixed draft.</summary>
[RegisterComponent]
public sealed partial class WGMarineCraftComponent : Component
{
    /// <summary>The original helm is the only seat that can steer this grid.</summary>
    public EntityUid Seat { get; internal set; }
    internal bool Submersible;
    internal bool Grounded;
    internal bool Moored;
}

/// <summary>Marks the launch's original helm. Moving the chair onto another grid disables it.</summary>
[RegisterComponent]
public sealed partial class WGMarineHelmComponent : Component;

public sealed partial class WGOceanSystem
{
    [Dependency] private CEZLevelsSystem _transit = default!;

    [Dependency] private WGFloodSystem _flood = default!;

    private void InitializeCraft()
    {
        SubscribeLocalEvent<WGMarineHelmComponent, GetVerbsEvent<Verb>>(OnBallast);
        SubscribeLocalEvent<WGMarineHelmComponent, ExaminedEvent>(OnHelmExamined);
    }

    private void OnHelmExamined(Entity<WGMarineHelmComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("wg-liquids-helm"));
    }

    private bool Pilot(EntityUid seat, EntityUid user)
    {
        return TryComp<BuckleComponent>(user, out var buckle) && buckle.BuckledTo == seat &&
               _blocker.CanConsciouslyPerformAction(user) && Transform(seat).Anchored;
    }

    private void OnBallast(Entity<WGMarineHelmComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var seat = ent.Owner;
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !Pilot(seat, user) ||
            Transform(seat).GridUid is not { } hull || !TryComp<WGMarineCraftComponent>(hull, out var craft) ||
            craft.Seat != seat || !TryComp<WGOceanLayerComponent>(Transform(hull).MapUid, out var sea))
            return;

        var moored = craft.Moored;
        if (moored || NearPier(hull, sea))
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString(moored ? "wg-liquids-cast-off" : "wg-liquids-moor"),
                Act = () =>
                {
                    if (Pilot(seat, user))
                        SetMoored(hull, !moored);
                },
            });
        }
        if (!craft.Submersible || moored)
            return;

        var ascending = sea.Submerged;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(ascending ? "wg-liquids-blow" : "wg-liquids-ballast"),
            Act = () =>
            {
                if (Pilot(seat, user) && !ChangeLayer(hull, ascending))
                    _popup.PopupEntity(Loc.GetString("wg-liquids-trim"), seat, user);
            },
        });
    }

    private bool NearPier(EntityUid hull, WGOceanLayerComponent layer)
    {
        if (!layer.Sites.TryGetValue("pontoon", out var pier) || !TryComp<MapGridComponent>(pier, out var platform) ||
            !TryComp<MapGridComponent>(hull, out var grid))
            return false;
        var dock = _transform.GetWorldMatrix(pier).TransformBox(platform.LocalAABB);
        return _transform.GetWorldMatrix(hull).TransformBox(grid.LocalAABB).Enlarged(3f).Intersects(dock);
    }

    /// <summary>Tie a stopped launch to the fixed pontoon. Only undo a lock set by this system.</summary>
    public bool SetMoored(EntityUid hull, bool moored)
    {
        if (!TryComp<WGMarineCraftComponent>(hull, out var craft) || craft.Moored == moored ||
            !TryComp<PhysicsComponent>(hull, out var body) ||
            moored && (body.BodyType != BodyType.Dynamic || body.LinearVelocity.LengthSquared() > 0.1f ||
                !TryComp<WGOceanLayerComponent>(Transform(hull).MapUid, out var layer) || !NearPier(hull, layer)))
            return false;
        _physics.SetBodyType(hull, moored ? BodyType.Static : BodyType.Dynamic, body: body);
        craft.Moored = moored;
        return true;
    }

    /// <summary>Check the entire landing before transferring riders and compartments.</summary>
    public bool ChangeLayer(EntityUid hull, bool ascending)
    {
        if (!TryComp<WGMarineCraftComponent>(hull, out var craft) || craft.Moored || !craft.Submersible ||
            Transform(hull).MapUid is not { } from || !TryComp<WGOceanLayerComponent>(from, out var sea) ||
            sea.Submerged != ascending || !TryComp<PhysicsComponent>(hull, out var body) ||
            body.LinearVelocity.LengthSquared() > 0.1f || !TryComp<MapGridComponent>(hull, out var grid) ||
            !TryComp<BiomeComponent>(sea.Other, out var biome) || !TryComp<MapGridComponent>(sea.Other, out var target))
            return false;

        var to = sea.Other;
        var position = _transform.GetWorldPosition(hull);
        _biome.WgLoadStairsLanding((to, biome, target), _map.WorldToTile(to, target, position));
        var nearby = new List<Entity<MapGridComponent>>();
        _map.FindGridsIntersecting(Transform(to).MapID, _transform.GetWorldMatrix(hull).TransformBox(grid.LocalAABB).Enlarged(0.1f),
            ref nearby, approx: false, includeMap: false);
        var grounded = Grounding(hull, grid, ascending ? to : from, Vector2.Zero, 1f);
        if (nearby.Count != 0 || grounded != 0)
        {
            Log.Debug($"Ballast blocked at {position}, {nearby.Count} hulls and {grounded} tiles below draft");
            return false;
        }
        if (!_transit.WgChangeBallast(hull, to))
            return false;
        _flood.Wake(hull);
        return true;
    }

    /// <summary>Count tiles below draft. A beached boat can back off towards deeper water.</summary>
    private int Grounding(EntityUid hull, MapGridComponent grid, EntityUid surface, Vector2 offset, float draft)
    {
        var ground = Comp<MapGridComponent>(surface);
        var matrix = _transform.GetWorldMatrix(hull);
        var count = 0;
        foreach (var tile in _map.GetAllTiles(hull, grid))
        {
            if (tile.Tile.IsEmpty)
                continue;
            var point = Vector2.Transform((Vector2) tile.GridIndices + new Vector2(0.5f), matrix) + offset;
            var at = _map.WorldToTile(surface, ground, point);
            if (!_map.TryGetTile(ground, at, out var bed) || _turf.GetContentTileDefinition(bed).WGLiquidDepth < draft)
                count++;
        }
        return count;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateSinking();
        UpdateSwimActions();
        var craft = EntityQueryEnumerator<WGMarineCraftComponent, MapGridComponent, PhysicsComponent>();
        while (craft.MoveNext(out var uid, out var vessel, out var grid, out var body))
        {
            if (body.BodyType != BodyType.Dynamic || Transform(uid).MapUid is not { } map ||
                !TryComp<WGOceanLayerComponent>(map, out var sea))
                continue;
            var seat = vessel.Seat;
            var buttons = MoveButtons.None;
            if (TryComp<StrapComponent>(seat, out var strap) && Transform(seat).GridUid == uid)
            {
                foreach (var driver in strap.BuckledEntities)
                {
                    if (Pilot(seat, driver) && TryComp<InputMoverComponent>(driver, out var mover))
                        buttons = mover.HeldMoveButtons;
                }
            }

            var wanted = Vector2.Zero;
            if ((buttons & MoveButtons.Up) != 0) wanted.Y++;
            if ((buttons & MoveButtons.Down) != 0) wanted.Y--;
            if ((buttons & MoveButtons.Left) != 0) wanted.X--;
            if ((buttons & MoveButtons.Right) != 0) wanted.X++;
            if (wanted == Vector2.Zero && body.LinearVelocity == Vector2.Zero)
                continue;
            if (wanted != Vector2.Zero)
            {
                var heading = _transform.GetWorldRotation(uid).RotateVec(Vector2.Normalize(wanted));
                var surface = sea.Submerged ? sea.Other : map;
                var draft = sea.Submerged ? 1f : vessel.Submersible ? 0.6f : 0.2f;
                var at = _map.WorldToTile(surface, Comp<MapGridComponent>(surface), _transform.GetWorldPosition(uid));
                if (_map.TryGetTile(Comp<MapGridComponent>(surface), at, out var bed))
                    heading += (Vector2) WGSeaSpillSystem.Current(at, _turf.GetContentTileDefinition(bed).WGLiquidDepth) * 0.08f;
                var current = Grounding(uid, grid, surface, Vector2.Zero, draft);
                var ahead = Grounding(uid, grid, surface, heading * 0.65f, draft);
                vessel.Grounded = current > 0 || ahead > 0;
                wanted = ahead > current || current > 0 && ahead >= current
                    ? Vector2.Zero : heading * (current > 0 ? 1f : vessel.Submersible ? 3f : 5f);
            }

            var velocity = Vector2.Lerp(body.LinearVelocity, wanted, Math.Min(frameTime * 10f, 1f));
            _physics.SetLinearVelocity(uid, velocity.LengthSquared() < 0.001f ? Vector2.Zero : velocity, body: body);
        }
    }
}

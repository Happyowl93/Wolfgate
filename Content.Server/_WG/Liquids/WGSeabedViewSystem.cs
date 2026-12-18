using Robust.Server.GameStates;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Content.Shared._WG.Liquids;

namespace Content.Server._WG.Liquids;

/// <summary>Include nearby exposed seabed bodies in a surface observer's visibility set.</summary>
public sealed partial class WGSeabedViewSystem : EntitySystem
{
    [Dependency] private WGLiquidSystem _water = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _time = default!;

    private const int Limit = 64;
    private readonly Dictionary<EntityUid, List<EntityUid>> _views = new();
    private readonly HashSet<EntityUid> _near = new();
    private TimeSpan _next;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ActorComponent, ExpandPvsEvent>(OnExpand);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_time.CurTime < _next)
            return;
        _next = _time.CurTime + TimeSpan.FromSeconds(0.25);

        foreach (var list in _views.Values)
            list.Clear();
        var viewers = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (viewers.MoveNext(out var uid, out _, out var xf))
        {
            if (xf.MapUid is not { } surface || !TryComp<WGOceanLayerComponent>(surface, out var ocean) ||
                ocean.Submerged || !TryComp<MapGridComponent>(surface, out var grid) || TerminatingOrDeleted(ocean.Other))
                continue;

            var box = Box2.CenteredAround(_transform.GetWorldPosition(xf), new System.Numerics.Vector2(32f));
            _near.Clear();
            _lookup.GetEntitiesIntersecting(ocean.Other, box, _near, LookupFlags.Uncontained | LookupFlags.Approximate);
            foreach (var body in _near)
            {
                if (!HasComp<PhysicsComponent>(body) || !TryComp<TransformComponent>(body, out var target) ||
                    target.ParentUid != ocean.Other || !box.Contains(target.LocalPosition) ||
                    _water.SeabedViewDepth((surface, grid), target.LocalPosition.Floored()) <= 0f)
                    continue;
                if (!_views.TryGetValue(uid, out var list))
                    _views.Add(uid, list = new List<EntityUid>());
                list.Add(body);
                if (list.Count == Limit)
                    break;
            }
        }

        foreach (var (uid, view) in _views)
        {
            if (view.Count == 0)
                _views.Remove(uid);
        }
    }

    /// <summary>Use ordinary visibility masks. Never expand inventories or follow cargo onto another grid.</summary>
    private void OnExpand(Entity<ActorComponent> ent, ref ExpandPvsEvent args)
    {
        if (!_views.TryGetValue(ent.Owner, out var list) ||
            !TryComp<WGOceanLayerComponent>(Transform(ent).MapUid, out var ocean) || ocean.Submerged)
            return;
        foreach (var uid in list)
        {
            if (!TerminatingOrDeleted(uid) && Transform(uid).ParentUid == ocean.Other)
                (args.Entities ??= new List<EntityUid>(list.Count)).Add(uid);
        }
    }
}

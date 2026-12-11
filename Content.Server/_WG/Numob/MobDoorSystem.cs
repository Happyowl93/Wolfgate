using Content.Server.NPC.Events;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.NPC;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>Opens closed doors on a mob's path as it nears them.</summary>
public sealed partial class MobDoorSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private NumobSystem _ai = default!;
    [Dependency] private SharedDoorSystem _door = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private EntityQuery<DoorComponent> _doorQuery;

    public override void Initialize()
    {
        base.Initialize();
        _doorQuery = GetEntityQuery<DoorComponent>();

        SubscribeLocalEvent<MobDoorUseComponent, NPCSteeringEvent>(OnSteering);
    }

    private void OnSteering(Entity<MobDoorUseComponent> ent, ref NPCSteeringEvent args)
    {
        if (!_ai.Running
            || !args.Steering.CurrentPath.TryPeek(out var node)
            || (node.Data.Flags & PathfindingBreadcrumbFlag.Door) == 0x0)
            return;

        var now = _timing.CurTime;
        if (now < ent.Comp.NextTry || !TryComp<MapGridComponent>(node.GraphUid, out var grid))
            return;

        var position = _transform.ToMapCoordinates(node.Coordinates).Position;
        if ((position - args.WorldPosition).Length() > ent.Comp.Range)
            return;

        ent.Comp.NextTry = now + ent.Comp.Cooldown;
        foreach (var uid in _map.GetLocalAnchoredEntities(node.GraphUid, grid, node.Box))
        {
            if (_doorQuery.TryComp(uid, out var door) && door.State == DoorState.Closed)
                _door.TryOpen(uid, door, ent);
        }
    }
}

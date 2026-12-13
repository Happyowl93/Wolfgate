using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob;

/// <summary>A route relative to the spawn grid. An empty route uses module-supplied patrol points.</summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class MobPatrolComponent : Component
{
    /// <summary>Side of a square patrol area, in tiles.</summary>
    [DataField]
    public int AreaSize = 6;

    /// <summary>Pick areas when no route or duty supplies a destination.</summary>
    [DataField] public bool Roam;

    /// <summary>Most areas the grid remembers. The oldest is dropped past this.</summary>
    [DataField]
    public int MaxAreas = 64;

    [DataField] public List<MobPatrolPoint> Route = new();
    [DataField] public MobPatrolMode Mode = MobPatrolMode.Loop;
    [ViewVariables] public EntityCoordinates Origin = EntityCoordinates.Invalid;
    [ViewVariables] public int Index;
    [ViewVariables] public int Direction = 1;
    /// <summary>A stop's deadline, or null until arrival. Map pauses only extend an active wait.</summary>
    [AutoPausedField] public TimeSpan? LeaveAt;
}

/// <summary>Ordered stops at the end. Loop wraps, ping-pong reverses, random excludes the current point.</summary>
public enum MobPatrolMode : byte { Ordered, Loop, PingPong, Random }

/// <summary>Offset in local tiles and time spent at a stop.</summary>
[DataDefinition]
public sealed partial class MobPatrolPoint
{
    [DataField(required: true)] public Vector2 Offset;
    [DataField] public TimeSpan Wait;
}

/// <summary>Advance on arrival or an actual movement failure. An interrupted visit keeps its index.</summary>
public sealed partial class MobPatrolSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;

    private void OnStartup(Entity<MobPatrolComponent> ent, ref ComponentStartup args)
    {
        if (ent.Comp.Route.Count > 0)
            ent.Comp.Origin = Transform(ent).Coordinates;
    }

    /// <summary>Wait out the stop, or skip it when movement failed.</summary>
    public bool Advance(MobPatrolComponent route, bool blocked)
    {
        var count = route.Route.Count;
        if (route.Index >= count)
            return true;

        if (!blocked)
        {
            route.LeaveAt ??= _timing.CurTime + route.Route[route.Index].Wait;
            if (_timing.CurTime < route.LeaveAt)
                return false;
        }

        route.LeaveAt = null;
        switch (route.Mode)
        {
            case MobPatrolMode.Ordered:
                route.Index++;
                break;
            case MobPatrolMode.Random when count > 1:
                route.Index = (route.Index + 1 + _random.Next(count - 1)) % count;
                break;
            case MobPatrolMode.PingPong when count > 1:
                if (route.Index + route.Direction < 0 || route.Index + route.Direction >= count)
                    route.Direction *= -1;
                route.Index += route.Direction;
                break;
            default:
                route.Index = (route.Index + 1) % count;
                break;
        }

        return true;
    }
}

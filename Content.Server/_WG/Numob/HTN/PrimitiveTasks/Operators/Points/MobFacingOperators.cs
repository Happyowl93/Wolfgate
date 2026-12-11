using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Faces the threat a wary mob watches.</summary>
[NumobRequires(typeof(MobWaryComponent))]
public sealed partial class MobFaceWaryOperator : MobFacingOperator
{
    private MobWarySystem _wary = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _wary = sysManager.GetEntitySystem<MobWarySystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var own = TransformSystem.GetMapCoordinates(owner);
        if (!_wary.TryGetThreat(owner, out var threat) || threat.MapId != own.MapId)
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        return Task.FromResult(Face(own, threat));
    }
}

/// <summary>Faces the hostile, or else the alert.</summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobFaceAlertOperator : MobFacingOperator
{
    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var own = TransformSystem.GetMapCoordinates(owner);
        MapCoordinates point;
        if (Senses.Sense(owner) is { Hostile: not null } senses)
            point = TransformSystem.ToMapCoordinates(senses.HostilePosition, false);
        else if (!Senses.TryGetAlert(owner, out point, out _))
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        if (point.MapId != own.MapId)
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        return Task.FromResult(Face(own, point));
    }
}

/// <summary>Faces near where the hostile was last seen, off by up to <see cref="Step"/> degrees.</summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobFaceGuardOperator : MobFacingOperator
{
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>The most degrees the facing is off the last seen position.</summary>
    [DataField]
    public float Step;

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var own = TransformSystem.GetMapCoordinates(owner);
        var senses = EntManager.GetComponent<MobSensesComponent>(owner);
        var lastSeen = TransformSystem.ToMapCoordinates(senses.LastSeenPosition, false);
        if (lastSeen.MapId != own.MapId)
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        var angle = (lastSeen.Position - own.Position).ToWorldAngle() + Angle.FromDegrees(_random.NextFloat(-Step, Step));
        return Task.FromResult(Face(angle));
    }
}

/// <summary>Faces a point the mob glances at, alone or following an ally's glance.</summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobFaceGlanceOperator : MobFacingOperator
{
    /// <summary>Blackboard key of the point glanced at.</summary>
    [DataField]
    public string GlanceKey = "GlancePoint";

    /// <summary>Blackboard key set when the glance follows an ally's.</summary>
    [DataField]
    public string GlanceFollowKey = "GlanceFollow";

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (EntManager.HasComponent<NPCSteeringComponent>(owner) || !Senses.TryGlance(owner, out var point, out var follow))
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((true, new Dictionary<string, object>
        {
            { RotateKey, (point.Position - TransformSystem.GetMapCoordinates(owner).Position).ToWorldAngle() },
            { GlanceKey, point },
            { GlanceFollowKey, follow },
        }));
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (blackboard.TryGetValue<MapCoordinates>(GlanceKey, out var point, EntManager))
            Senses.StartGlance(owner, point, blackboard.GetValueOrDefault<bool>(GlanceFollowKey, EntManager));
    }
}

/// <summary>Faces the danger a fleeing mob has run far enough from.</summary>
[NumobRequires(typeof(MobMoraleComponent))]
public sealed partial class MobFaceSafeOperator : MobFacingOperator
{
    private MobMoraleSystem _morale = default!;

    /// <summary>Face the danger at any distance while it is out of sight, for a mob with nowhere to run.</summary>
    [DataField]
    public bool Cornered;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _morale = sysManager.GetEntitySystem<MobMoraleSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var held = Cornered ? Senses.Sense(owner) is not { HostileVisible: true } : _morale.IsSafe(owner);
        if (!held || !_morale.TryGetFleeFrom(owner, out var from))
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        return Task.FromResult(Face(TransformSystem.GetMapCoordinates(owner), from));
    }
}

/// <summary>Faces the origin of the mob's search.</summary>
[NumobRequires(typeof(MobSearchComponent))]
public sealed partial class MobFaceSearchOriginOperator : MobFacingOperator
{
    private MobSearchSystem _search = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _search = sysManager.GetEntitySystem<MobSearchSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var search = EntManager.GetComponent<MobSearchComponent>(owner);
        var own = TransformSystem.GetMapCoordinates(owner);
        if (!_search.TryGetSearch((owner, search), out var state))
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        var origin = TransformSystem.ToMapCoordinates(state.Origin, false);
        if (own.MapId != origin.MapId)
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        return Task.FromResult(Face(own, origin));
    }
}

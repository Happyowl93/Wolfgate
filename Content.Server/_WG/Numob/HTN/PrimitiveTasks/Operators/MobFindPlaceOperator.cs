using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Picks the nearest free place of a kind the mob knows on its grid (<see cref="MobPlacesSystem"/>), such as an
/// armory or an air supply, and stores it and its coordinates. Claimed while the plan runs. Finds nothing, it doesn't
/// look again for <see cref="Retry"/> seconds.
/// </summary>
[NumobRequires]
public sealed partial class MobFindPlaceOperator : MobOperator
{
    private MobErrandSystem _errands = default!;
    private MobPlacesSystem _places = default!;

    [Dependency] private IEntityManager _entManager = default!;

    /// <summary>The kind of place to find.</summary>
    [DataField(required: true)]
    public ProtoId<MobPlaceKindPrototype> Kind;

    /// <summary>Only places within this many metres; zero takes any on the grid.</summary>
    [DataField]
    public float Range;

    /// <summary>Only places that also pass this whitelist.</summary>
    [DataField]
    public EntityWhitelist? Whitelist;

    /// <summary>Blackboard key the place goes in.</summary>
    [DataField, NumobKey(true)]
    public string Key = "Place";

    /// <summary>Blackboard key the place's coordinates go in.</summary>
    [DataField, NumobKey(true)]
    public string CoordinatesKey = "PlaceCoordinates";

    /// <summary>Whether other mobs leave the place alone while the plan runs.</summary>
    [DataField]
    public bool Claim = true;

    /// <summary>Seconds before looking again after finding nothing.</summary>
    [DataField]
    public float Retry = 10f;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _errands = sysManager.GetEntitySystem<MobErrandSystem>();
        _places = sysManager.GetEntitySystem<MobPlacesSystem>();
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_places.TryFindPlace(owner, Kind, Range, out var place, Whitelist))
        {
            HoldRetry(owner, TimeSpan.FromSeconds(Retry));
            return Task.FromResult<(bool, Dictionary<string, object>?)>((false, null));
        }

        var effects = new Dictionary<string, object>
        {
            { Key, place },
            { CoordinatesKey, _entManager.GetComponent<TransformComponent>(place).Coordinates },
        };
        return Task.FromResult<(bool, Dictionary<string, object>?)>((true, effects));
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (Claim && blackboard.TryGetValue<EntityUid>(Key, out var place, _entManager))
            _errands.ClaimUntilReleased(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), place);
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        if (Claim && blackboard.TryGetValue<EntityUid>(Key, out var place, _entManager))
            _errands.Release(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), place);

        blackboard.Remove<EntityUid>(Key);
    }
}

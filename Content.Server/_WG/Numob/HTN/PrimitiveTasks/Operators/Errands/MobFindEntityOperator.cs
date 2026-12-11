using Content.Server.NPC;
using Content.Shared.Whitelist;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;

/// <summary>Where a thing a mob looks for has to be.</summary>
public enum MobFindPlacement : byte
{
    Any,

    /// <summary>Lying loose: not fixed down and not in a bag, a hand or a container.</summary>
    Loose,

    /// <summary>Fixed down, as a machine or a piece of furniture is.</summary>
    Anchored,
}

/// <summary>Finds the nearest thing that passes the whitelist: a loose item to pick up, or a machine to walk to.</summary>
[NumobRequires]
public sealed partial class MobFindEntityOperator : MobFindOperator
{
    [Dependency] private IComponentFactory _factory = default!;
    private SharedContainerSystem _containers = default!;
    private EntityLookupSystem _lookup = default!;
    private EntityWhitelistSystem _whitelist = default!;
    private EntityQuery<TransformComponent> _xforms;

    [DataField(required: true)]
    public EntityWhitelist Whitelist = new();

    /// <summary>Things that pass this are left out.</summary>
    [DataField]
    public EntityWhitelist? Blacklist;

    [DataField]
    public MobFindPlacement Placement = MobFindPlacement.Any;

    /// <summary>
    /// How long every mob leaves the thing alone when a step of the plan fails with it still lying where it was, so
    /// one that can't be reached or taken isn't gone for again at once. A plan cut off by a fight or a command
    /// rejects nothing.
    /// </summary>
    [DataField]
    public TimeSpan Reject;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _containers = sysManager.GetEntitySystem<SharedContainerSystem>();
        _lookup = sysManager.GetEntitySystem<EntityLookupSystem>();
        _whitelist = sysManager.GetEntitySystem<EntityWhitelistSystem>();
        _xforms = EntManager.GetEntityQuery<TransformComponent>();
    }

    protected override IEnumerable<EntityUid> Candidates(EntityUid owner, TransformComponent xform, MapCoordinates origin)
    {
        // A whitelist every match of which has one component: only the things that have it are looked at. They are
        // the whole server's, so the grid or map and the range are checked on their transforms before anything else.
        if (Whitelist.Components is { Length: > 0 } names && OnlyComponent(names)
            && _factory.TryGetRegistration(names[0], out var registration))
        {
            var ownGrid = xform.GridUid;
            if (SameGrid && ownGrid == null)
                yield break;

            var within = Range * Range;
            foreach (var (uid, _) in EntManager.GetAllComponents(registration.Type))
            {
                if (!_xforms.TryGetComponent(uid, out var candidate)
                    || (SameGrid ? candidate.GridUid != ownGrid : candidate.MapID != origin.MapId))
                    continue;

                var at = Xform.GetMapCoordinates(uid, candidate);
                if (at.MapId == origin.MapId && (at.Position - origin.Position).LengthSquared() < within)
                    yield return uid;
            }

            yield break;
        }

        // Loose and anchored things alike are children of their grid.
        if (SameGrid && xform.GridUid is { } grid)
        {
            var children = EntManager.GetComponent<TransformComponent>(grid).ChildEnumerator;
            while (children.MoveNext(out var child))
            {
                yield return child;
            }

            yield break;
        }

        foreach (var uid in _lookup.GetEntitiesInRange(origin, Range))
        {
            yield return uid;
        }
    }

    /// <summary>
    /// Whether everything the whitelist passes has its first component: it names all it needs, or names one
    /// component and nothing else it would match on.
    /// </summary>
    private bool OnlyComponent(string[] names)
    {
        // Sizes match on their own, whatever RequireAll says.
        if (Whitelist.Sizes is { Count: > 0 })
            return false;

        return Whitelist.RequireAll
            || names.Length == 1 && Whitelist.Tags is not { Count: > 0 } && Whitelist.MindRoles is not { Length: > 0 };
    }

    protected override bool Accept(EntityUid owner, EntityUid candidate, TransformComponent xform)
    {
        if (!_whitelist.IsValid(Whitelist, candidate) || _whitelist.IsWhitelistPass(Blacklist, candidate))
            return false;

        return Placement switch
        {
            MobFindPlacement.Loose => !xform.Anchored && !_containers.IsEntityInContainer(candidate),
            MobFindPlacement.Anchored => xform.Anchored,
            _ => true,
        };
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        // Before the base drops the key.
        if (Reject > TimeSpan.Zero && PlanFailed(blackboard)
            && blackboard.TryGetValue<EntityUid>(Key, out var target, EntManager)
            && EntManager.TryGetComponent<TransformComponent>(target, out var xform)
            && !xform.Anchored && !_containers.IsEntityInContainer(target))
            Errands.Reject(target, Reject);

        base.PlanShutdown(blackboard);
    }
}

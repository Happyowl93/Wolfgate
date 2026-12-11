using Content.Server.NPC;
using Content.Shared.Whitelist;
using Robust.Shared.Containers;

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

    [DataField(required: true)]
    public EntityWhitelist Whitelist = new();

    /// <summary>Things that pass this are left out.</summary>
    [DataField]
    public EntityWhitelist? Blacklist;

    [DataField]
    public MobFindPlacement Placement = MobFindPlacement.Any;

    /// <summary>
    /// How long every mob leaves the thing alone when the plan ends with it still lying where it was, so one that
    /// can't be reached or taken isn't gone for again at once.
    /// </summary>
    [DataField]
    public TimeSpan Reject;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _containers = sysManager.GetEntitySystem<SharedContainerSystem>();
        _lookup = sysManager.GetEntitySystem<EntityLookupSystem>();
        _whitelist = sysManager.GetEntitySystem<EntityWhitelistSystem>();
    }

    protected override IEnumerable<EntityUid> Candidates(EntityUid owner, TransformComponent xform)
    {
        // A whitelist that names a component: only the things that have it are looked at.
        if (Whitelist.Components is { Length: > 0 } names && _factory.TryGetRegistration(names[0], out var registration))
        {
            foreach (var (uid, _) in EntManager.GetAllComponents(registration.Type))
            {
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

        foreach (var uid in _lookup.GetEntitiesInRange(owner, Range))
        {
            yield return uid;
        }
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
        if (Reject > TimeSpan.Zero && blackboard.TryGetValue<EntityUid>(Key, out var target, EntManager)
            && EntManager.TryGetComponent<TransformComponent>(target, out var xform)
            && !xform.Anchored && !_containers.IsEntityInContainer(target))
            Errands.Reject(target, Reject);

        base.PlanShutdown(blackboard);
    }
}

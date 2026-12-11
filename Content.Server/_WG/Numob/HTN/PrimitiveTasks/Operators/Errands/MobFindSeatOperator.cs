using Content.Shared.Buckle.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;

/// <summary>Finds the nearest free seat: a fixed chair, stool or bench nobody sits in.</summary>
[NumobRequires]
public sealed partial class MobFindSeatOperator : MobFindOperator
{
    private EntityWhitelistSystem _whitelist = default!;

    /// <summary>Seats that pass this are left out, such as beds and operating tables.</summary>
    [DataField]
    public EntityWhitelist? Blacklist;

    public MobFindSeatOperator()
    {
        Key = "Seat";
        CoordinatesKey = "SeatCoordinates";
        Claim = true;
    }

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _whitelist = sysManager.GetEntitySystem<EntityWhitelistSystem>();
    }

    protected override IEnumerable<EntityUid> Candidates(EntityUid owner, TransformComponent xform, MapCoordinates origin)
    {
        var seats = EntManager.EntityQueryEnumerator<StrapComponent>();
        while (seats.MoveNext(out var uid, out _))
        {
            yield return uid;
        }
    }

    protected override bool Accept(EntityUid owner, EntityUid candidate, TransformComponent xform)
    {
        if (!xform.Anchored || !EntManager.TryGetComponent<StrapComponent>(candidate, out var strap) || !strap.Enabled
            || strap.Position != StrapPosition.Stand || _whitelist.IsWhitelistPass(Blacklist, candidate))
            return false;

        foreach (var sitter in strap.BuckledEntities)
        {
            if (sitter != owner)
                return false;
        }

        return true;
    }
}

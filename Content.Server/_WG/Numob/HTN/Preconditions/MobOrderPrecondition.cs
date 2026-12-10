using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met while the mob's current order is the given kind.</summary>
public sealed partial class MobOrderPrecondition : HTNPrecondition, INumobRequirements
{
    private MobOrderSystem _order = default!;

    /// <summary>The order to match.</summary>
    [DataField(required: true)]
    public MobOrderKind Kind;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _order = sysManager.GetEntitySystem<MobOrderSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _order.GetOrder(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) == Kind;
    }

    public void GetRequirements(List<Type> required)
    {
        if (Kind != MobOrderKind.None)
            required.Add(typeof(MobOrderComponent));
    }
}

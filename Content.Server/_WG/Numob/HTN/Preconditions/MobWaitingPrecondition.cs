using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met while the mob holds back for an ally, unless it sees a hostile with a clear line of fire.</summary>
[NumobRequires(typeof(MobOrderComponent))]
public sealed partial class MobWaitingPrecondition : HTNPrecondition
{
    private MobAimSystem _aim = default!;
    private MobOrderSystem _order = default!;
    private MobSensesSystem _senses = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _aim = sysManager.GetEntitySystem<MobAimSystem>();
        _order = sysManager.GetEntitySystem<MobOrderSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_order.IsWaiting(owner))
            return false;

        return _senses.Sense(owner) is not { HostileVisible: true } || _aim.IsBlocked(owner);
    }
}

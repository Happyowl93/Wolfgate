using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob's line of fire has been blocked long enough that it should move.</summary>
[NumobRequires(typeof(MobAimComponent))]
public sealed partial class MobFireBlockedPrecondition : HTNPrecondition
{
    private MobAimSystem _aim = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _aim = sysManager.GetEntitySystem<MobAimSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _aim.IsBlocked(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

using Content.Server._WG.Numob;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>
/// 1 unless another mob has claimed the target or it is being left alone (<see cref="MobErrandSystem.Free"/>). A
/// <c>MobClaimOperator</c> after the pick claims it.
/// </summary>
public sealed partial class WGTargetUnclaimedCon : MobUtilityConsideration
{
    public override float GetScore(IEntityManager entMan, EntityUid owner, EntityUid target)
    {
        return entMan.System<MobErrandSystem>().Free(owner, target) ? 1f : 0f;
    }
}

using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>1 when the target is on the grid the crewman serves (his post's grid), else the grid he stands on.</summary>
public sealed partial class WGTargetOnHomeGridCon : MobUtilityConsideration
{
    public override float GetScore(IEntityManager entMan, EntityUid owner, EntityUid target)
    {
        var home = entMan.System<WGCrewSystem>().HomeGrid(owner) ?? entMan.GetComponent<TransformComponent>(owner).GridUid;
        return home != null && entMan.GetComponent<TransformComponent>(target).GridUid == home ? 1f : 0f;
    }
}

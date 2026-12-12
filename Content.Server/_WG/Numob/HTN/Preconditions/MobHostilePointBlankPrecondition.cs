using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Requires a loaded gun and a visible target at close range.</summary>
[NumobRequires(typeof(MobKeepDistanceComponent), typeof(MobSensesComponent))]
public sealed partial class MobHostilePointBlankPrecondition : HTNPrecondition
{
    private NumobSystem _ai = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _ai.StandsAndFires(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

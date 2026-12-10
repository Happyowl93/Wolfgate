using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met until the guard time has passed since the mob last had a hostile.</summary>
[NumobRequires(typeof(MobSensesComponent))]
public sealed partial class MobOnGuardPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _entManager.TryGetComponent<MobSensesComponent>(owner, out var senses) && _timing.CurTime < senses.GuardUntil;
    }
}

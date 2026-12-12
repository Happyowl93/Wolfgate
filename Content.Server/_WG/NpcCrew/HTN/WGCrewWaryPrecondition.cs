using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>
/// The crewman's wary state (<see cref="MobWarySystem.GetActingState"/>) is one of these: a non-fighter given the
/// shelter trait (<see cref="WGCrewSystem.ShelterTrait"/>) runs from an alarm or cowers. Calm without that trait.
/// </summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewWaryPrecondition : HTNPrecondition
{
    private MobWarySystem _wary = default!;

    /// <summary>The states that meet it.</summary>
    [DataField(required: true)]
    public List<MobWaryState> States = new();

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _wary = sysManager.GetEntitySystem<MobWarySystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return States.Contains(_wary.GetActingState(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
    }
}

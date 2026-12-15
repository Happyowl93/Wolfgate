using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>The crewman's duty is one of those listed, or with <see cref="Invert"/> none of them.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewDutyPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    /// <summary>Duties from <see cref="Content.Shared._WG.NpcCrew.WGCrewDuties"/>.</summary>
    [DataField(required: true)]
    public HashSet<string> Duties = new();

    [DataField]
    public bool Invert;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _entManager.TryGetComponent<WGCrewComponent>(owner, out var crew)
            && Duties.Contains(crew.Duty) != Invert;
    }
}

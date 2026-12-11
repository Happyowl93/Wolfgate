using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.NpcCrew.HTN;

/// <summary>Whether the crewman has a weapon in hand or one in a slot to draw. Inverted, he goes looking for one.</summary>
[NumobRequires(typeof(WGCrewComponent))]
public sealed partial class WGCrewArmedPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField]
    public bool Invert;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _entManager.System<WGCrewWeaponSystem>().HasWeapon(owner) != Invert;
    }
}

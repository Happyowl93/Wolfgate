using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob has every listed component.</summary>
public sealed partial class MobHasComponentPrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IComponentFactory _factory = default!;

    /// <summary>The components the mob must have.</summary>
    [DataField(required: true)]
    public ComponentRegistry Components = new();

    /// <summary>Met when the mob lacks any of the components instead.</summary>
    [DataField]
    public bool Invert;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        foreach (var name in Components.Keys)
        {
            if (!_entManager.HasComponent(owner, _factory.GetRegistration(name).Type))
                return Invert;
        }

        return !Invert;
    }
}

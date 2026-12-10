using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._WG.Numob.HTN.Preconditions;

/// <summary>Met when the mob has a gun.</summary>
[NumobRequires]
public sealed partial class MobHasGunPrecondition : HTNPrecondition
{
    private NumobSystem _ai = default!;

    /// <summary>Met when the mob has no gun instead.</summary>
    [DataField]
    public bool Invert;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _ai.HasGun(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) != Invert;
    }
}

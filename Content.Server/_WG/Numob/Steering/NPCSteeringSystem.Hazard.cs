using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Robust.Shared.Map;

namespace Content.Server.NPC.Systems;

/// <summary>Hazard-aware mobs stop short of a tile that would hurt them, such as fire, instead of walking into it, unless they are fighting.</summary>
public sealed partial class NPCSteeringSystem
{
    [Dependency] private MobHazardSystem _mobHazard = default!;
    [Dependency] private MobEvaGearSystem _mobGear = default!;

    /// <summary>
    /// Whether a hazard-aware mob's next step is onto a tile that would hurt it, when it isn't in one already. A mob
    /// on its way to pressure gear goes on: the gear is what gets it through.
    /// </summary>
    private bool IsMobHazardAhead(EntityUid uid, EntityCoordinates target)
    {
        if (!_numob.Running
            || !TryComp<MobHazardComponent>(uid, out var hazard)
            || HasComp<NPCMeleeCombatComponent>(uid)
            || HasComp<NPCRangedCombatComponent>(uid))
            return false;

        if (!_mobHazard.IsHazard((uid, hazard), target)
            || _mobHazard.InHazard((uid, hazard))
            || _mobGear.HasClaim(uid))
            return false;

        _mobGear.NoteStopped(uid, target);
        return true;
    }
}

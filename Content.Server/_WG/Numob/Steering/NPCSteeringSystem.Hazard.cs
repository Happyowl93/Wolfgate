using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Robust.Shared.Map;

namespace Content.Server.NPC.Systems;

/// <summary>Hazard-aware mobs stop short of a tile that would hurt them, such as fire, instead of walking into it, unless they are fighting.</summary>
public sealed partial class NPCSteeringSystem
{
    [Dependency] private MobHazardSystem _mobHazard = default!;

    /// <summary>Whether a hazard-aware mob's next step is onto a tile that would hurt it, when it isn't in one already.</summary>
    private bool IsMobHazardAhead(EntityUid uid, EntityCoordinates target)
    {
        if (!_numob.Running
            || !TryComp<MobHazardComponent>(uid, out var hazard)
            || HasComp<NPCMeleeCombatComponent>(uid)
            || HasComp<NPCRangedCombatComponent>(uid))
            return false;

        return _mobHazard.IsHazard((uid, hazard), target) && !_mobHazard.InHazard((uid, hazard));
    }
}

using Content.Server._WG.Numob;

namespace Content.Server.NPC.Systems;

/// <summary>Mob AI hooks in NPC steering.</summary>
public sealed partial class NPCSteeringSystem
{
    [Dependency] private NumobSystem _numob = default!;
    [Dependency] private MobWindowCareSystem _mobWindowCare = default!;

    /// <summary>Whether a mob with window care leaves the obstacle alone, as smashing it would vent the room.</summary>
    private bool MobSparesObstacle(EntityUid uid, EntityUid obstacle)
    {
        return _numob.Running && _mobWindowCare.SparesObstacle(uid, obstacle);
    }
}

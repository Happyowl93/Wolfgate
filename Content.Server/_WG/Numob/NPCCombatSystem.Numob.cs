using Content.Server._WG.Numob;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server.NPC.Systems;

public sealed partial class NPCCombatSystem
{
    /// <summary>
    /// Where a numob shot goes: the aim point, or off by the miss distance when the miss chance rolls.
    /// </summary>
    private EntityCoordinates MobAim(EntityUid uid, EntityCoordinates target)
    {
        if (!TryComp<MobAimComponent>(uid, out var aim) || !_random.Prob(aim.MissChance))
            return target;

        return target.Offset(_random.NextVector2(aim.MissMin, aim.MissMax));
    }
}

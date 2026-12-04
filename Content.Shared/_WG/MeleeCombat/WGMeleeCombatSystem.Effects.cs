using System.Numerics;
using Robust.Shared.Player;

namespace Content.Shared._WG.MeleeCombat;

public sealed partial class WGMeleeCombatSystem
{
    [Dependency] private ISharedPlayerManager _player = default!;

    /// <summary>
    /// Has every client near <paramref name="subject"/> draw a melee effect. The client of <paramref name="predictor"/>,
    /// whose input set it off, draws its own as it predicts and is left out of the server's send.
    /// </summary>
    private void Effect(WGMeleeEffect effect, EntityUid subject, EntityUid? other, EntityUid? weapon, EntityUid predictor,
        Vector2 direction = default)
    {
        if (_net.IsServer)
        {
            var sent = new WGMeleeEffectEvent(effect, GetNetEntity(subject), GetNetEntity(other), GetNetEntity(weapon),
                direction);
            RaiseNetworkEvent(sent, Filter.Pvs(subject, entityManager: EntityManager).RemovePlayerByAttachedEntity(predictor));
            return;
        }

        if (!_timing.IsFirstTimePredicted || _player.LocalEntity != predictor)
            return;

        RaiseLocalEvent(new WGMeleeEffectEvent(effect, GetNetEntity(subject), GetNetEntity(other), GetNetEntity(weapon),
            direction));
    }

    /// <summary>The way a body faces, as a world vector.</summary>
    private Vector2 Facing(EntityUid uid)
    {
        return _transform.GetWorldRotation(uid).ToWorldVec();
    }
}

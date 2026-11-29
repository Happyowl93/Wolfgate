using Content.Shared.Hands.Components;

namespace Content.Client.Hands.Systems;

public sealed partial class HandsSystem
{
    /// <summary>Draws what somebody holds anew, for a body it has another place on.</summary>
    public void WgRefreshHands(EntityUid uid)
    {
        if (!TryComp<HandsComponent>(uid, out var hands))
            return;

        foreach (var hand in hands.Hands.Values)
        {
            if (hand.HeldEntity is { } held)
                UpdateHandVisuals(uid, held, hand, hands);
        }
    }
}

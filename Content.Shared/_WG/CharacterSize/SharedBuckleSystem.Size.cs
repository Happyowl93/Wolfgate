using Content.Shared._WG.CharacterSize;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;

namespace Content.Shared.Buckle;

public abstract partial class SharedBuckleSystem
{
    [Dependency] private SharedCharacterSizeSystem _sizes = default!;

    /// <summary>Reserve a temporary strap for the rider who accepted this offer.</summary>
    public bool StartRide(EntityUid carrier, EntityUid rider)
    {
        if (HasComp<StrapComponent>(carrier) || !TryComp<BuckleComponent>(rider, out var buckle))
            return false;

        var strap = AddComp<StrapComponent>(carrier);
        strap.BuckleOnInteractHand = false;
        strap.Size = buckle.Size;
        if (TryBuckle(rider, rider, carrier, buckle))
            return true;

        RemComp<StrapComponent>(carrier);
        return false;
    }

    /// <summary>Use the normal buckle completion and cancellation checks for a tight seat.</summary>
    private bool Sit(EntityUid user, EntityUid seat, BuckleComponent buckle, bool popup = true)
    {
        var delay = _sizes.SeatDelay(user, seat);
        if (delay == 0)
            return TryBuckle(user, user, seat, buckle, popup);

        return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, delay, new BuckleDoAfterEvent(), user, user, seat)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
        });
    }
}

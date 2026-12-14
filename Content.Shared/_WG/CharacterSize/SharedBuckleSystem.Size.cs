using Content.Shared._WG.CharacterSize;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;

namespace Content.Shared.Buckle;

public abstract partial class SharedBuckleSystem
{
    [Dependency] private SharedCharacterSizeSystem _sizes = default!;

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

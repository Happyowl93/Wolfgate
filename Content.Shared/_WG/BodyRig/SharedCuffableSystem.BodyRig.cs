using Content.Shared.Cuffs.Components;
using Content.Shared.Humanoid;

namespace Content.Shared.Cuffs;

public abstract partial class SharedCuffableSystem
{
    /// <summary>Whether one pair of cuffs binds all hands, as it does on a custom body, which can have any number.</summary>
    private bool WgBindsAll(EntityUid uid)
    {
        return CompOrNull<HumanoidAppearanceComponent>(uid)?.BodyRig != null;
    }

    /// <summary>How many hands the cuffs on someone bind.</summary>
    private int WgBoundHands(EntityUid uid, CuffableComponent cuffable)
    {
        return cuffable.CuffedHandCount > 0 && WgBindsAll(uid) ? int.MaxValue : cuffable.CuffedHandCount;
    }
}

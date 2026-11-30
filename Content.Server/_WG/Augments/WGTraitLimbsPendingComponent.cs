using Content.Shared._WG.Augments;
using Robust.Shared.Prototypes;

namespace Content.Server._WG.Augments;

/// <summary>On a body whose traits' limbs go in once its custom body is fitted, as that decides which limbs it has.</summary>
[RegisterComponent]
public sealed partial class WGTraitLimbsPendingComponent : Component
{
    /// <summary>The limbs, and the slots they go in.</summary>
    [ViewVariables]
    public List<(WGAugmentSlot Slot, EntProtoId Limb)> Limbs = new();
}

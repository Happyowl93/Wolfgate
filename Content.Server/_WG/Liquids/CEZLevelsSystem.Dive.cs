using Content.Server._WG.Liquids;
using Content.Shared._CE.ZLevels.Core.Components;

namespace Content.Server._CE.ZLevels.Core;

public sealed partial class CEZLevelsSystem
{
    /// <summary>Move only an undocked bathyscaphe to its paired ocean layer. Ordinary hulls keep their floor.</summary>
    internal bool WgChangeBallast(EntityUid hull, EntityUid target)
    {
        if (!TryComp<WGMarineCraftComponent>(hull, out var craft) || !craft.Submersible ||
            !TryComp<WGOceanLayerComponent>(Transform(hull).MapUid, out var source) || source.Other != target ||
            !TryComp<CEZMapComponent>(target, out var destination))
            return false;
        var group = new HashSet<EntityUid>();
        _shuttle.GetAllDockedShuttles(hull, group);
        if (group.Count != 1)
            return false;
        MoveGridSetToMap(group, target, source.Submerged ? 1 : -1, destination.Depth);
        return Transform(hull).MapUid == target;
    }
}

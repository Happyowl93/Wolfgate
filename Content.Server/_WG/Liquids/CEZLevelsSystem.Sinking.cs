using Content.Server._WG.Liquids;
using Content.Shared._CE.ZLevels.Core.Components;

namespace Content.Server._CE.ZLevels.Core;

public sealed partial class CEZLevelsSystem
{
    /// <summary>Transfer riders and cargo together. Never pull a docked or multi-level structure apart.</summary>
    internal bool WgSinkHull(EntityUid hull, EntityUid target)
    {
        if (!TryComp<WGOceanLayerComponent>(Transform(hull).MapUid, out var surface) || surface.Submerged ||
            surface.Other != target || !TryComp<CEZMapComponent>(target, out var bed) ||
            TryGetGridNetwork(hull, out var network) && network.Comp.Grids.Count > 1)
            return false;

        foreach (var dock in _dockSystem.GetDocks(hull))
        {
            if (TryComp<Content.Server.Shuttles.Components.DockingComponent>(dock, out var port) && port.Docked)
                return false;
        }
        var group = new HashSet<EntityUid> { hull };
        MoveGridSetToMap(group, target, -1, bed.Depth);
        return Transform(hull).MapUid == target;
    }
}

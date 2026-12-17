using Content.Shared._Mono.Ships.Components;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared._WG.ShipAccess;
using Content.Shared._WG.ShipCommand;
using Content.Shared._WG.Xenonids.Construction;
using Content.Shared._WG.Xenonids.Hive;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction.Events;
using Content.Shared.Station.Components;

namespace Content.Shared._WG.Xenonids;

public sealed partial class XenoSystem
{
    private void OnShipInteraction(Entity<XenoComponent> xeno, ref InteractionAttemptEvent args)
    {
        if (args.Target is { } target && IsProtectedShipPart(target))
            args.Cancelled = true;
    }

    /// <summary>Protects installed ship fixtures except doors. Detached thrusters keep their own protection.</summary>
    public bool IsProtectedShipPart(EntityUid target)
    {
        if (HasComp<WGXenoProtectedComponent>(target))
            return true;

        if (!TryComp(target, out TransformComponent? xform) || xform.GridUid is not { } grid ||
            (!xform.Anchored && target != grid) || HasComp<DoorComponent>(target) ||
            _mobStateQuery.HasComp(target) || _xenoFriendlyQuery.HasComp(target) ||
            HasComp<XenoConstructComponent>(target) || HasComp<HiveMemberComponent>(target))
            return false;

        if (HasComp<VesselComponent>(grid) || HasComp<ShuttleDeedComponent>(grid) ||
            HasComp<WGShipAccessComponent>(grid) || HasComp<WGShipCommandComponent>(grid))
            return true;

        return HasComp<WGXenoShipPropulsionComponent>(grid) && !HasComp<StationMemberComponent>(grid);
    }
}

using Content.Server._Mono.FireControl;
using Content.Server._Mono.SpaceArtillery.Components;
using Content.Server._WG.CombatConsole;
using Content.Server.DeviceLinking.Components;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._WG.AsteroidMining;
using Content.Shared._WG.Planets;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.Server._WG.ShipCombat;

/// <summary>Blocks ship weapons on planetary layers below orbit and in the gaps between them.</summary>
public sealed partial class WGPlanetFireSystem : EntitySystem
{
    [Dependency] private SharedPopupSystem _popup = default!;

    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();
        // Direct triggers and queued bursts can bypass the console. ShipShields handles FireControllable.
        SubscribeLocalEvent<SpaceArtilleryComponent, AttemptShootEvent>(OnAttempt);
        SubscribeLocalEvent<GunSignalControlComponent, AttemptShootEvent>(OnAttempt);
    }

    /// <summary>Check individual mounts so a mixed selection can still use flares and mining equipment.</summary>
    public bool Restricted(EntityUid mount)
    {
        return BelowOrbit(Transform(mount).MapUid) &&
               !HasComp<WGFlareLauncherComponent>(mount) && !HasComp<WGMiningBeamEmitterComponent>(mount);
    }

    /// <summary>Explain silent mounts to the console or cockpit operator.</summary>
    public void WarnGunner(EntityUid console, EntityUid actor, FireControlServerComponent server, List<NetEntity> selected)
    {
        if (!BelowOrbit(Transform(console).MapUid))
            return;

        foreach (var net in selected)
        {
            if (!TryGetEntity(net, out var gun) || !server.Controlled.Contains(gun.Value) || !Restricted(gun.Value))
                continue;

            _popup.PopupEntity(Loc.GetString("wg-ship-guns-below-orbit"), console, actor);
            return;
        }
    }

    /// <summary>A convoy between layers travels on a temporary map without its own planet marker.</summary>
    private bool BelowOrbit(EntityUid? map)
    {
        if (TryComp<CEZTransitMapComponent>(map, out var transit))
            return HasComp<WGPlanetLayerComponent>(transit.LowerMap) ||
                   HasComp<WGPlanetLayerComponent>(transit.UpperMap);

        return HasComp<WGPlanetLayerComponent>(map) && !HasComp<WGOrbitLayerComponent>(map);
    }

    private void OnAttempt<T>(Entity<T> ent, ref AttemptShootEvent args) where T : Component
    {
        if (!args.Cancelled && Restricted(ent.Owner))
            args.Cancelled = true;
    }
}

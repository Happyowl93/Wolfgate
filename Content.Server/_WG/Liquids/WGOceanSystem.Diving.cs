using Content.Server._WG.Caverns;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared._CE.ZLevels.Core.EntitySystems;
using Content.Shared._WG.Liquids;
using Content.Shared.ActionBlocker;
using Content.Shared.Atmos;
using Content.Shared.Buckle.Components;
using Content.Shared.Maps;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Parallax.Biomes;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._WG.Liquids;

public sealed partial class WGOceanSystem
{
    [Dependency] private WGLiquidSystem _water = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private CESharedZLevelsSystem _levels = default!;
    [Dependency] private WGCavernStairsSystem _rescue = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private TurfSystem _turf = default!;

    [Dependency] private SharedAudioSystem _audio = default!;
    private static readonly SoundSpecifier Drowning = new SoundPathSpecifier("/Audio/Effects/Chemistry/bubbles.ogg");

    private void InitializeDiving()
    {
        SubscribeNetworkEvent<WGSwimRequest>(OnSwim);
        SubscribeLocalEvent<RespiratorComponent, DamageChangedEvent>(OnDrowning);
        SubscribeLocalEvent<InputMoverComponent, GetVerbsEvent<Verb>>(OnDiveVerb);
        SubscribeLocalEvent<RespiratorComponent, InhaleLocationEvent>(OnBreathe, after: new[] { typeof(InternalsSystem) });
    }

    private void OnSwim(WGSwimRequest request, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } uid ||
            !TryComp<WGOceanLayerComponent>(Transform(uid).GridUid, out var layer) || layer.Submerged != request.Ascending)
            return;
        if (!TryCross(uid, request.Ascending))
            _popup.PopupEntity(Loc.GetString("wg-liquids-blocked"), uid, uid);
    }

    private bool HeadUnder(EntityUid uid)
    {
        var xform = Transform(uid);
        if (xform.GridUid is not { } grid || xform.ParentUid != grid)
            return false;
        if (HasComp<WGSwimBelowComponent>(grid) ||
            TryComp<WGFloodComponent>(grid, out var flooded) &&
            flooded.Water.GetValueOrDefault(xform.LocalPosition.Floored()) >= 900)
            return true;
        var depth = _water.Contact(uid).Depth;
        return depth >= 0.45f && _mobs.IsIncapacitated(uid) ||
               depth >= WGSwimming.MinimumDepth && TryComp<StaminaComponent>(uid, out var stamina) &&
               WGSwimming.Reserve(stamina) <= 0f;
    }

    /// <summary>Only actual oxygen loss makes noise. Breathing checks and functioning internals stay quiet.</summary>
    private void OnDrowning(Entity<RespiratorComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageDelta != null && args.DamageDelta.DamageDict.TryGetValue("Asphyxiation", out var loss) &&
            loss > 0 && HeadUnder(ent))
            _audio.PlayPvs(Drowning, ent, AudioParams.Default.WithVolume(-3f).WithPitchScale(0.72f));
    }

    /// <summary>Internals supply gas before open water does.</summary>
    private void OnBreathe(Entity<RespiratorComponent> ent, ref InhaleLocationEvent args)
    {
        if (args.Gas != null || !HeadUnder(ent))
            return;
        var submerged = HasComp<WGSwimBelowComponent>(Transform(ent).GridUid);

        // Use the ordinary lung metabolism. Water breathers metabolise vapour, air breathers run out of oxygen.
        var water = new GasMixture(Atmospherics.BreathVolume) { Temperature = submerged ? 285.15f : 298.15f };
        water.SetMoles(Gas.WaterVapor, 0.021f);
        args.Gas = water;
    }

    private void OnDiveVerb(Entity<InputMoverComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (args.User != ent.Owner || !args.CanInteract || !args.CanAccess ||
            !TryComp<WGOceanLayerComponent>(Transform(ent).GridUid, out var layer) ||
            !layer.Submerged && _water.Contact(ent).Depth < WGSwimming.MinimumDepth)
            return;

        var uid = ent.Owner;
        var ascending = layer.Submerged;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(ascending ? "wg-liquids-surface-verb" : "wg-liquids-dive"),
            Act = () =>
            {
                if (!TryCross(uid, ascending))
                    _popup.PopupEntity(Loc.GetString("wg-liquids-blocked"), uid, uid);
            },
        });
    }

    /// <summary>Load the far side before moving. A swimmer can surface only in open water.</summary>
    public bool TryCross(EntityUid uid, bool ascending)
    {
        if (TerminatingOrDeleted(uid) || !_blocker.CanInteract(uid, uid) ||
            !HasComp<InputMoverComponent>(uid) || HasComp<MapGridComponent>(uid) ||
            TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled)
            return false;

        var xform = Transform(uid);
        if (xform.GridUid is not { } from || xform.ParentUid != from ||
            !TryComp<WGOceanLayerComponent>(from, out var layer) || layer.Submerged != ascending ||
            !ascending && _water.Contact(uid).Depth < WGSwimming.MinimumDepth ||
            !TryComp<BiomeComponent>(layer.Other, out var biome) ||
            !TryComp<MapGridComponent>(layer.Other, out var target))
            return false;

        var to = layer.Other;
        var position = _transform.GetWorldPosition(xform);
        var index = _map.WorldToTile(to, target, position);
        _biome.WgLoadStairsLanding((to, biome, target), index);
        if (!_map.TryGetTileRef(to, target, index, out var tile) || tile.Tile.IsEmpty ||
            ascending && _turf.GetContentTileDefinition(tile).WGLiquidDepth <= 0f ||
            !_map.TryFindGridAt(Transform(to).MapID, position, out var landing, out _) || landing != to)
            return false;

        var pulled = CompOrNull<PullerComponent>(uid)?.Pulling;
        if (!_levels.TryMove(uid, ascending ? 1 : -1) || Transform(uid).MapUid != to)
            return false;

        _levels.SetZPosition(uid, 0);
        _levels.SetZVelocity(uid, 0);
        if (pulled is { } other && !TerminatingOrDeleted(other) && !HasComp<MapGridComponent>(other) &&
            !Transform(other).Anchored && Transform(other).MapUid == from &&
            _levels.TryMove(other, ascending ? 1 : -1))
            _rescue.BringPulledSoon(uid, other);

        return true;
    }
}

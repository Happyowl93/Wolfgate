using Content.Shared._WG.RMCCore.Deafness;
using Content.Shared._WG.RMCCore.CameraShake;
using Content.Shared._WG.Xenonids.Parasite;
using Content.Shared._WG.Xenonids.Plasma;
using Content.Shared.Coordinates;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.StatusEffect;
using Content.Shared.Stunnable;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;

namespace Content.Shared._WG.Xenonids.Screech;

public sealed partial class XenoScreechSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private XenoPlasmaSystem _xenoPlasma = default!;
    [Dependency] private EntityLookupSystem _entityLookup = default!;
    [Dependency] private ExamineSystemShared _examineSystem = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private StatusEffectsSystem _status = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedDeafnessSystem _deaf = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private XenoSystem _xeno = default!;
    [Dependency] private RMCCameraShakeSystem _cameraShake = default!;

    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();
    private readonly HashSet<Entity<MobStateComponent>> _closeMobs = new();
    private readonly List<(EntityUid Target, bool Close)> _targets = new();
    private readonly HashSet<Entity<XenoParasiteComponent>> _parasites = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<XenoScreechComponent, XenoScreechActionEvent>(OnXenoScreechAction);
    }

    private void OnXenoScreechAction(Entity<XenoScreechComponent> xeno, ref XenoScreechActionEvent args)
    {
        if (args.Handled)
            return;

        var attempt = new XenoScreechAttemptEvent();
        RaiseLocalEvent(xeno, ref attempt);

        if (attempt.Cancelled)
            return;

        if (!_xenoPlasma.TryRemovePlasmaPopup(xeno.Owner, xeno.Comp.PlasmaCost))
            return;

        if (!TryComp(xeno, out TransformComponent? xform))
            return;

        args.Handled = true;

        if (_net.IsServer)
            _audio.PlayPvs(xeno.Comp.Sound, xeno);

        _closeMobs.Clear();
        _entityLookup.GetEntitiesInRange(xform.Coordinates, xeno.Comp.ParalyzeRange, _closeMobs);

        _mobs.Clear();
        _entityLookup.GetEntitiesInRange(xform.Coordinates, xeno.Comp.StunRange, _mobs);
        _mobs.UnionWith(_closeMobs);

        // Count visible people once across both rings before applying any effects.
        _targets.Clear();
        var people = 0;
        foreach (var receiver in _mobs)
        {
            var close = _closeMobs.Contains(receiver);
            if (!_xeno.CanAbilityAttackTarget(xeno, receiver) ||
                HasComp<XenoParasiteComponent>(receiver) ||
                !_examineSystem.InRangeUnOccluded(xeno, receiver) ||
                !_status.CanApplyEffect(receiver, "Stun") ||
                close && !_status.CanApplyEffect(receiver, "KnockedDown"))
                continue;

            _targets.Add((receiver.Owner, close));
            if (HasComp<HumanoidAppearanceComponent>(receiver))
                people++;
        }

        var scale = 1.0 - Math.Clamp(people - 1, 0, 4) * 0.125;
        foreach (var (target, close) in _targets)
        {
            var stunned = close
                ? _stun.TryParalyze(target, xeno.Comp.ParalyzeTime * scale, false)
                : _stun.TryStun(target, xeno.Comp.StunTime * scale, false);
            if (!stunned)
                continue;

            _cameraShake.ShakeCamera(target,
                close ? xeno.Comp.CloseScreenShakeShakes : xeno.Comp.FarScreenShakeShakes,
                close ? xeno.Comp.CloseScreenShakeStrength : xeno.Comp.FarScreenShakeStrength);
            _deaf.TryDeafen(target, (close ? xeno.Comp.CloseDeafTime : xeno.Comp.FarDeafTime) * scale, false);
        }

        _parasites.Clear();
        _entityLookup.GetEntitiesInRange(xform.Coordinates, xeno.Comp.ParasiteStunRange, _parasites);

        foreach (var receiver in _parasites)
        {
            if (_mobState.IsDead(receiver) || !_stun.TryStun(receiver, xeno.Comp.ParasiteStunTime, false))
                continue;

            _cameraShake.ShakeCamera(receiver, xeno.Comp.CloseScreenShakeShakes, xeno.Comp.CloseScreenShakeStrength);
        }

        if (_net.IsServer)
            SpawnAttachedTo(xeno.Comp.Effect, xeno.Owner.ToCoordinates());
    }
}

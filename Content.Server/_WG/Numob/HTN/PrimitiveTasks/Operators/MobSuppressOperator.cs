using Content.Shared.Interaction;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Systems;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;

/// <summary>Fires scattered shots at the hostile or where it was last seen, for a time or an order.</summary>
public sealed partial class MobSuppressOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    private NumobSystem _ai = default!;
    private NPCCombatSystem _combat = default!;
    private MobCoverSystem _cover = default!;
    private MobInventorySystem _inventory = default!;
    private MobOrderSystem _order = default!;
    private MobSensesSystem _senses = default!;
    private RotateToFaceSystem _rotate = default!;
    private SharedGunSystem _gun = default!;
    private SharedTransformSystem _transform = default!;
    private MobWindowCareSystem _windowCare = default!;

    private const string ShotsKey = "SuppressShots";
    private const double FacingTolerance = 2;
    private static readonly Angle TurnTolerance = Angle.FromDegrees(30);

    /// <summary>Blackboard key of the seconds left to fire.</summary>
    [DataField(required: true)]
    public string Key = string.Empty;

    /// <summary>Fires at a visible hostile, else at where a hidden hostile was last seen.</summary>
    [DataField]
    public bool Visible;

    /// <summary>Runs while the mob has a suppress order instead of on a timer, at whichever position applies.</summary>
    [DataField]
    public bool Order;

    /// <summary>Fires at a visible hostile through grille or glass until the shot is clear, unless it vents.</summary>
    [DataField]
    public bool Blocked;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _ai = sysManager.GetEntitySystem<NumobSystem>();
        _combat = sysManager.GetEntitySystem<NPCCombatSystem>();
        _cover = sysManager.GetEntitySystem<MobCoverSystem>();
        _inventory = sysManager.GetEntitySystem<MobInventorySystem>();
        _order = sysManager.GetEntitySystem<MobOrderSystem>();
        _senses = sysManager.GetEntitySystem<MobSensesSystem>();
        _rotate = sysManager.GetEntitySystem<RotateToFaceSystem>();
        _gun = sysManager.GetEntitySystem<SharedGunSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
        _windowCare = sysManager.GetEntitySystem<MobWindowCareSystem>();
    }

    public override Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        // Update fails at once without these, which would replan into this task every tick.
        if (!_entManager.TryGetComponent<MobAimComponent>(owner, out var aim) || !_gun.TryGetGun(owner, out _))
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((false, null));

        if (Blocked)
            return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((CanBreakThrough(owner), null));

        var valid = _entManager.TryGetComponent<MobSensesComponent>(owner, out var senses)
            && senses.LastSeenPosition.MapId != MapId.Nullspace
            && (senses.HostileVisible
                ? Visible || Order
                : !Visible
                    && (Order || senses.Hostile != null)
                    && _cover.IsExposed(senses.LastSeenPosition, _transform.GetMapCoordinates(owner)));

        // One burst at where the hostile hid, then no more until it shows itself again or the wait is over.
        if (valid && !Order && !senses!.HostileVisible
            && _timing.CurTime < aim.NextBlindFire
            && senses.LastSeen <= aim.BlindFireSeen)
            valid = false;

        // Fire around a visible hostile comes in short runs with a wait between them.
        if (valid && Visible && !Order && _timing.CurTime < aim.NextPressure)
            valid = false;

        return Task.FromResult<(bool Valid, Dictionary<string, object>? Effects)>((valid, null));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var timer = 0f;
        if (!Order && !blackboard.TryGetValue(Key, out timer, _entManager)
            || !_entManager.TryGetComponent<MobSensesComponent>(owner, out var senses)
            || !_entManager.TryGetComponent<MobAimComponent>(owner, out var aim)
            || !Order && senses.HostileVisible != (Visible || Blocked)
            || senses.LastSeenPosition.MapId == MapId.Nullspace
            || !_combat.CanNpcShoot(owner)
            || !_gun.TryGetGun(owner, out var gunEnt))
            return HTNOperatorStatus.Failed;

        if (Blocked && senses.Hostile is { } hostile && _ai.HasClearShot(owner, hostile))
            return HTNOperatorStatus.Finished;

        var gunUid = gunEnt.Owner;
        var gun = gunEnt.Comp;

        if (Order)
        {
            if (_order.GetOrder(owner) != MobOrderKind.Suppress)
                return HTNOperatorStatus.Finished;
        }
        else
        {
            timer -= frameTime;
            blackboard.SetValue(Key, timer);
            if (timer <= 0f)
                return HTNOperatorStatus.Finished;
        }

        var xform = _entManager.GetComponent<TransformComponent>(owner);
        var own = _transform.GetMapCoordinates(owner, xform);
        var visible = Order ? senses.HostileVisible : Visible || Blocked;
        var target = visible ? senses.HostilePosition : senses.LastSeenPosition;
        if (own.MapId != target.MapId)
            return HTNOperatorStatus.Failed;

        // A mob short of ammo doesn't spend it on a place where it sees nobody.
        var ammo = _inventory.GetAmmoState(owner);
        if (!visible && ammo >= MobAmmoState.Low)
            return HTNOperatorStatus.Finished;

        var goal = (target.Position - own.Position).ToWorldAngle();
        var facing = _transform.GetWorldRotation(xform);
        if (Math.Abs(Angle.ShortestDistance(facing, goal).Degrees) > FacingTolerance
            && !_rotate.TryRotateTo(owner, goal, frameTime, TurnTolerance, float.MaxValue, xform)
            || !_gun.CanShoot(gun))
            return HTNOperatorStatus.Continuing;

        var shots = blackboard.GetValueOrDefault<int>(ShotsKey, _entManager);
        var pressure = Visible && !Order;
        var rounds = pressure ? aim.PressureRounds
            : ammo == MobAmmoState.Plenty ? aim.SuppressRounds
            : Math.Max(1, aim.SuppressRounds / 2);
        if (shots >= rounds)
            return HTNOperatorStatus.Finished;

        var scatter = visible
            ? _random.NextVector2(aim.PressureMissMin, aim.PressureMissMax)
            : _random.NextVector2(aim.SuppressScatter);
        var scattered = new MapCoordinates(target.Position + scatter, target.MapId);
        // A shot that was refused, such as an ally in the line, doesn't use up the burst.
        var fired = aim.Shots;
        _gun.AttemptShoot(owner, gunUid, gun, _transform.ToCoordinates(scattered));
        if (aim.Shots != fired)
        {
            blackboard.SetValue(ShotsKey, shots + 1);
            if (pressure)
                aim.NextPressure = _timing.CurTime + aim.PressureCooldown;

            if (!visible)
            {
                aim.NextBlindFire = _timing.CurTime + aim.BlindFireCooldown;
                aim.BlindFireSeen = senses.LastSeen;
            }

            _ai.Tally(visible ? NumobStat.PressureShots : NumobStat.HiddenShots);
        }

        return HTNOperatorStatus.Continuing;
    }

    /// <summary>Whether the mob sees its hostile, has no clear shot and may shoot through what is in the way.</summary>
    private bool CanBreakThrough(EntityUid owner)
    {
        if (_senses.Sense(owner) is not { Hostile: { } hostile, HostileVisible: true } senses
            || _ai.HasClearShot(owner, hostile))
            return false;

        return !_windowCare.Cares(owner)
            || !_windowCare.VentingWindowOnLine(owner, _transform.GetMapCoordinates(owner), senses.HostilePosition, 0f);
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<int>(ShotsKey);
        if (Order)
            _order.Clear(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        else
            blackboard.Remove<float>(Key);
    }
}

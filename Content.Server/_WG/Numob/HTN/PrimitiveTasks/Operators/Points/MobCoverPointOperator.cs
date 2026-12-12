using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;

/// <summary>Picks a point by <see cref="MobTacticsSystem.PickCoverPoint"/>, claims it and tells the squad.</summary>
public abstract partial class MobCoverPointOperator : MobPointOperator
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    private MobBarkSystem _bark = default!;
    private MobErrandSystem _errands = default!;
    private MobSquadSystem _squad = default!;
    private SharedMapSystem _map = default!;

    /// <summary>Set on the plan when the point is a new pick, so it is remembered only if the plan runs.</summary>
    private const string PickedKey = "NumobCoverPicked";

    /// <summary>Score lost per path tile a squad mate is already walking.</summary>
    [DataField]
    public float SharedPathWeight = 0.5f;

    /// <summary>The kind of point this operator picks.</summary>
    protected abstract CoverPointMode Mode { get; }

    protected virtual float SideBonus => 0f;

    protected virtual float LaneWeight => 0f;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _bark = sysManager.GetEntitySystem<MobBarkSystem>();
        _errands = sysManager.GetEntitySystem<MobErrandSystem>();
        _squad = sysManager.GetEntitySystem<MobSquadSystem>();
        _map = sysManager.GetEntitySystem<SharedMapSystem>();
    }

    protected override async Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var weights = new CoverPickWeights(SideBonus, LaneWeight, SharedPathWeight);
        if (await Tactics.PickCoverPoint(owner, Mode, weights, blackboard, cancelToken) is not { } pick)
            return (false, null);

        var effects = new Dictionary<string, object> { { TargetKey, pick.Target } };
        if (pick.Path != null)
            effects[PathfindKey] = pick.Path;

        if (pick.Picked)
            effects[PickedKey] = true;

        return (true, effects);
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var picked = blackboard.TryGetValue<bool>(PickedKey, out var isPick, EntManager) && isPick;
        blackboard.Remove<bool>(PickedKey);
        if (!blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, EntManager)
            || !EntManager.TryGetComponent<MobCoverComponent>(owner, out var cover)
            || TransformSystem.GetGrid(target) is not { } gridUid
            || !EntManager.TryGetComponent<MapGridComponent>(gridUid, out var grid))
            return;

        if (picked)
            Tactics.Remember((owner, cover), Mode, target);

        _errands.ClaimTile(owner, gridUid, _map.LocalToTile(gridUid, grid, target), cover.ClaimTime);
        if (Mode is CoverPointMode.Flank or CoverPointMode.Approach)
            _squad.RequestSupport(owner);

        if (Mode is CoverPointMode.Flank or CoverPointMode.Fire or CoverPointMode.Clear)
        {
            _squad.StartMove(owner);
            _squad.EndWait(owner);
        }

        if (Mode == CoverPointMode.Flank && EntManager.TryGetComponent<MobFlankComponent>(owner, out var flank))
        {
            flank.NextFlank = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(flank.CooldownMin, flank.CooldownMax));
            _bark.TryBark(owner, MobBarkKind.Flank);
        }
    }
}

/// <summary>A tile hidden from the threat, or where the mob stands when it already is.</summary>
[NumobRequires(typeof(MobCoverComponent), typeof(MobSensesComponent))]
public sealed partial class MobPickCoverOperator : MobCoverPointOperator
{
    protected override CoverPointMode Mode => CoverPointMode.Cover;
}

/// <summary>A tile at an angle to the threat's line to the mob, on the side its squad gave it.</summary>
[NumobRequires(typeof(MobCoverComponent), typeof(MobSensesComponent), typeof(MobFlankComponent))]
public sealed partial class MobPickFlankOperator : MobCoverPointOperator
{
    /// <summary>Score a flanker gets for a point on the side its squad gave it.</summary>
    [DataField("sideBonus")]
    public float SideBonusScore = 6f;

    protected override CoverPointMode Mode => CoverPointMode.Flank;

    protected override float SideBonus => SideBonusScore;
}

/// <summary>A tile closer to the threat, for a mob closing in without a gun of its own.</summary>
[NumobRequires(typeof(MobCoverComponent), typeof(MobSensesComponent), typeof(MobFlankComponent))]
public sealed partial class MobPickApproachOperator : MobCoverPointOperator
{
    protected override CoverPointMode Mode => CoverPointMode.Approach;
}

/// <summary>A tile in the gun's band with a clear shot at the threat, near the mob's lane in its squad's line.</summary>
[NumobRequires(typeof(MobCoverComponent), typeof(MobSensesComponent))]
public sealed partial class MobPickFirePointOperator : MobCoverPointOperator
{
    /// <summary>Score lost per tile a line holder's point is off its lane.</summary>
    [DataField("laneWeight")]
    public float LaneWeightScore = 1f;

    protected override CoverPointMode Mode => CoverPointMode.Fire;

    protected override float LaneWeight => LaneWeightScore;
}

/// <summary>A tile with a shot at the threat that no ally stands in front of.</summary>
[NumobRequires(typeof(MobCoverComponent), typeof(MobSensesComponent), typeof(MobAimComponent))]
public sealed partial class MobPickClearPointOperator : MobCoverPointOperator
{
    protected override CoverPointMode Mode => CoverPointMode.Clear;
}

/// <summary>A tile out of the threat's sight no closer to it, for a mob told to wait.</summary>
[NumobRequires(typeof(MobCoverComponent), typeof(MobSensesComponent))]
public sealed partial class MobPickWaitPointOperator : MobCoverPointOperator
{
    protected override CoverPointMode Mode => CoverPointMode.Wait;
}

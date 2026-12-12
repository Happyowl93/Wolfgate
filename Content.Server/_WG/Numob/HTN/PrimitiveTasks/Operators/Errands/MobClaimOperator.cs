using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;

namespace Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;

/// <summary>
/// Claims the thing an earlier step picked, such as a utility query's pick, from the start of the task to the end of
/// the plan, so no other mob's find or <c>MobTargetUnclaimedCon</c> goes for it. Fails to plan when another mob holds it.
/// </summary>
[NumobRequires]
public sealed partial class MobClaimOperator : MobOperator
{
    [Dependency] private IEntityManager _entManager = default!;
    private MobErrandSystem _errands = default!;

    /// <summary>Blackboard key of the thing to claim.</summary>
    [DataField]
    public string Key = NumobBlackboard.Target;

    /// <summary>The longest the claim lasts, should the plan never end.</summary>
    [DataField]
    public TimeSpan ClaimTime = TimeSpan.FromMinutes(3);

    /// <summary>Blackboard key the claimed thing is kept under, so the claim is dropped even if the pick moves on.</summary>
    private string _claimedKey = string.Empty;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _errands = sysManager.GetEntitySystem<MobErrandSystem>();
        _claimedKey = $"{Key}Claimed";
    }

    protected override Task<(bool Valid, Dictionary<string, object>? Effects)> PlanMob(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var valid = blackboard.TryGetValue<EntityUid>(Key, out var target, _entManager)
                    && !_errands.ClaimedByOther(owner, target);
        return Task.FromResult<(bool, Dictionary<string, object>?)>((valid, null));
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        if (!blackboard.TryGetValue<EntityUid>(Key, out var target, _entManager))
            return;

        _errands.Claim(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), target, ClaimTime);
        blackboard.SetValue(_claimedKey, target);
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        if (blackboard.TryGetValue<EntityUid>(_claimedKey, out var target, _entManager))
            _errands.Release(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), target);

        blackboard.Remove<EntityUid>(_claimedKey);
    }
}

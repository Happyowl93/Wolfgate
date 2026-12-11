using Content.Server._WG.Remade.Director;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Timing;

namespace Content.Server._WG.Remade.AI;

/// <summary>A step of one of the Director's orders.</summary>
public abstract partial class WGRemadeOrderOperator : HTNOperator
{
    [Dependency] protected IEntityManager EntManager = default!;
    protected WGRemadeDirectorSystem Director = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Director = sysManager.GetEntitySystem<WGRemadeDirectorSystem>();
    }

    /// <summary>
    /// Finished, unless the step ended the plan itself: a new place to go drops it, and so does going into a vent or
    /// stopping to work, which put the brain to sleep. HTN must not be handed a finished task of a plan that is gone.
    /// </summary>
    protected HTNOperatorStatus Done(EntityUid owner)
    {
        return EntManager.TryGetComponent<HTNComponent>(owner, out var htn) && htn.Plan != null
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Continuing;
    }
}

/// <summary>At the vent it ran for, waits until no crewman is looking and goes in, to mend and come out far off.</summary>
public sealed partial class WGRemadeEnterVentOperator : WGRemadeOrderOperator
{
    private const string NextKey = "WGRemadeVentNext";

    [Dependency] private IGameTiming _timing = default!;

    /// <summary>Seconds between looks at whether it is seen.</summary>
    [DataField]
    public float Interval = 1f;

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var now = _timing.CurTime;
        if (blackboard.TryGetValue<TimeSpan>(NextKey, out var next, EntManager) && now < next)
            return HTNOperatorStatus.Continuing;

        blackboard.SetValue(NextKey, now + TimeSpan.FromSeconds(Interval));
        return Director.EnterVent(owner) ? Done(owner) : HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        blackboard.Remove<TimeSpan>(NextKey);
    }
}

/// <summary>At its building site, an Infector stops and works until the growth stands.</summary>
public sealed partial class WGRemadeRaiseGrowthOperator : WGRemadeOrderOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        Director.BeginWork(owner);
        return Done(owner);
    }
}

/// <summary>By the corpse it was sent for, takes hold of it to drag it off.</summary>
public sealed partial class WGRemadeTakeCorpseOperator : WGRemadeOrderOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        Director.TakeCorpse(owner);
        return Done(owner);
    }
}

/// <summary>At the vent with the corpse in tow, lets go of it and goes into the ducts with it.</summary>
public sealed partial class WGRemadeStashCorpseOperator : WGRemadeOrderOperator
{
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        Director.StashCorpse(owner);
        return Done(owner);
    }
}

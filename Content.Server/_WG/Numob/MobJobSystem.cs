using Content.Server._WG.Numob.HTN;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>How the plan with a job's walk ended.</summary>
public enum MobJobEnd : byte
{
    /// <summary>Every task of the plan ran to its end.</summary>
    Finished,

    /// <summary>A task of the plan failed.</summary>
    Failed,

    /// <summary>A better plan, a command or a forced replan cut it off.</summary>
    Interrupted,
}

/// <summary>
/// A job a mob does in steps, kept by its own entity system: which step it is at, where that step is done and what
/// doing it is. Trees read it with <c>MobJobPrecondition</c>, walk with <c>MobPickJobGoalOperator</c> and act with
/// <c>MobJobStepOperator</c>, so one branch serves every step done the same way. An entity system that implements
/// this is found by <see cref="MobJobSystem"/> without registering.
/// </summary>
public interface IMobJob
{
    /// <summary>The name trees call the job by.</summary>
    string JobName { get; }

    /// <summary>Every step the job has, by name.</summary>
    IReadOnlyCollection<string> Stages { get; }

    /// <summary>The step the mob is at.</summary>
    string Stage(EntityUid mob);

    /// <summary>Where the mob walks for its step, and how close counts as there if the job says. False with nowhere to go.</summary>
    bool Goal(EntityUid mob, out EntityCoordinates goal, out float? range);

    /// <summary>
    /// Does the step the plan was made for, where the mob stands: Finished when it is over, Continuing while the mob
    /// stays at it, Failed to drop the plan. A step with nothing to do once there is over at once.
    /// </summary>
    HTNOperatorStatus Act(EntityUid mob, string stage)
    {
        return HTNOperatorStatus.Finished;
    }

    /// <summary>The walk to the goal starts.</summary>
    void GoalStarted(EntityUid mob)
    {
    }

    /// <summary>The plan with the walk ends, and how.</summary>
    void GoalEnded(EntityUid mob, MobJobEnd end)
    {
    }
}

/// <summary>The jobs mobs do in steps, by the name trees call them: every entity system that implements <see cref="IMobJob"/>.</summary>
public sealed class MobJobSystem : EntitySystem
{
    private readonly Dictionary<string, IMobJob> _jobs = new();

    public override void Initialize()
    {
        base.Initialize();
        foreach (var type in EntityManager.EntitySysManager.GetEntitySystemTypes())
        {
            if (!typeof(IMobJob).IsAssignableFrom(type))
                continue;

            var job = (IMobJob) EntityManager.EntitySysManager.GetEntitySystem(type);
            if (!_jobs.TryAdd(job.JobName, job))
                Log.Error($"{type.Name} and {_jobs[job.JobName].GetType().Name} both call their job {job.JobName}.");
        }
    }

    /// <summary>Every job, by name.</summary>
    public IReadOnlyDictionary<string, IMobJob> Jobs => _jobs;

    /// <summary>The job of the name.</summary>
    public bool TryGet(string name, out IMobJob job)
    {
        return _jobs.TryGetValue(name, out job!);
    }

    /// <summary>The names of an enum's values, as a job's stages.</summary>
    public static IReadOnlyCollection<string> StagesOf<T>() where T : struct, Enum
    {
        return Enum.GetNames<T>();
    }

    /// <summary>Finished when the step is over, Continuing while the mob stays at it.</summary>
    public static HTNOperatorStatus Until(bool done)
    {
        return done ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }

    /// <summary>
    /// How the mob's plan is ending, from inside its plan shutdown: HTN marks a failed one on the blackboard, and a
    /// finished one has run past its last task.
    /// </summary>
    public MobJobEnd PlanEnd(EntityUid mob, NPCBlackboard blackboard)
    {
        if (blackboard.ContainsKey(NumobBlackboard.PlanFailed))
            return MobJobEnd.Failed;

        return TryComp<HTNComponent>(mob, out var htn) && htn.Plan is { } plan && plan.Index >= plan.Tasks.Count
            ? MobJobEnd.Finished
            : MobJobEnd.Interrupted;
    }
}

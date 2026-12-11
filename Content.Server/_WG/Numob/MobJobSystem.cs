using Robust.Shared.Map;

namespace Content.Server._WG.Numob;

/// <summary>
/// A job a mob does in steps, kept by its own entity system: which step it is at and where that step is done. Trees
/// read it with <c>MobJobPrecondition</c> and <c>MobPickJobGoalOperator</c>, one branch per step. An entity system
/// that implements this is found by <see cref="MobJobSystem"/> without registering.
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

    /// <summary>The walk to the goal starts.</summary>
    void GoalStarted(EntityUid mob)
    {
    }

    /// <summary>The plan with the walk ends, finished or not.</summary>
    void GoalEnded(EntityUid mob)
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
}

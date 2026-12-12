#nullable enable
using System.Collections.Generic;
using Content.Server._WG.Numob;
using Content.Server._WG.Numob.HTN;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>A job's walk tells its job when it starts and how its plan ended, so the job can clean up an interrupted step.</summary>
[TestFixture]
[TestOf(typeof(MobPickJobGoalOperator))]
public sealed class MobJobGoalTest
{
    /// <summary>The goal node plans the job's goal and range, starts it, and ends it as interrupted, finished or failed.</summary>
    [Test]
    public async Task GoalEndTellsTheJobHowThePlanEndedTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var probe = server.System<NumobJobProbeSystem>();

        try
        {
            await server.WaitAssertion(() =>
            {
                var entMan = server.EntMan;
                var mob = entMan.SpawnEntity("MobCow", map.GridCoords);
                var htn = entMan.GetComponent<HTNComponent>(mob);
                var blackboard = htn.Blackboard;
                var running = htn.Plan;
                var goal = new MobPickJobGoalOperator { Job = NumobJobProbeSystem.Name, RangeKey = "WGTestJobRange" };
                goal.Initialize(entMan.EntitySysManager);

                var (valid, effects) = goal.Plan(blackboard, default).GetAwaiter().GetResult();
                Assert.Multiple(() =>
                {
                    Assert.That(valid, Is.True, "the goal node did not plan the job's goal");
                    Assert.That(effects![goal.TargetKey], Is.EqualTo(entMan.GetComponent<TransformComponent>(mob).Coordinates));
                    Assert.That(effects[goal.RangeKey!], Is.EqualTo(NumobJobProbeSystem.Range), "the job's range was not passed on");
                });

                goal.Startup(blackboard);
                Assert.That(probe.Started, Does.Contain(mob), "the job was not told its walk started");

                var plan = new HTNPlan(
                    new List<HTNPrimitiveTask> { new() { Operator = goal } },
                    new List<int>(),
                    new List<Dictionary<string, object>?> { null });
                htn.Plan = plan;
                try
                {
                    goal.PlanShutdown(blackboard);
                    Assert.That(probe.Ended.GetValueOrDefault(mob), Is.EqualTo(MobJobEnd.Interrupted), "a plan cut off midway did not end interrupted");

                    blackboard.SetValue(NumobBlackboard.PlanFailed, true);
                    goal.PlanShutdown(blackboard);
                    Assert.That(probe.Ended.GetValueOrDefault(mob), Is.EqualTo(MobJobEnd.Failed), "a failed plan did not end failed");
                    blackboard.Remove<bool>(NumobBlackboard.PlanFailed);

                    plan.Index = plan.Tasks.Count;
                    goal.PlanShutdown(blackboard);
                    Assert.That(probe.Ended.GetValueOrDefault(mob), Is.EqualTo(MobJobEnd.Finished), "a plan run to its end did not end finished");
                }
                finally
                {
                    htn.Plan = running;
                }
            });
        }
        finally
        {
            probe.Started.Clear();
            probe.Ended.Clear();
        }

        await pair.CleanReturnAsync();
    }
}

/// <summary>A one-step job that walks the mob to where it stands and records how each walk began and ended.</summary>
public sealed class NumobJobProbeSystem : EntitySystem, IMobJob
{
    /// <summary>The name the goal node calls the job by.</summary>
    public const string Name = "WGTestNumobJob";

    /// <summary>The range the job gives its goal.</summary>
    public const float Range = 1.25f;

    private static readonly IReadOnlyCollection<string> JobStages = new[] { "Walk" };

    /// <summary>The mobs whose walk started.</summary>
    public readonly List<EntityUid> Started = new();

    /// <summary>How each mob's latest walk ended.</summary>
    public readonly Dictionary<EntityUid, MobJobEnd> Ended = new();

    string IMobJob.JobName => Name;
    IReadOnlyCollection<string> IMobJob.Stages => JobStages;
    string IMobJob.Stage(EntityUid mob) => MobJobSystem.Idle;

    bool IMobJob.Goal(EntityUid mob, out EntityCoordinates goal, out float? range)
    {
        goal = Transform(mob).Coordinates;
        range = Range;
        return true;
    }

    void IMobJob.GoalStarted(EntityUid mob) => Started.Add(mob);

    void IMobJob.GoalEnded(EntityUid mob, MobJobEnd end) => Ended[mob] = end;
}

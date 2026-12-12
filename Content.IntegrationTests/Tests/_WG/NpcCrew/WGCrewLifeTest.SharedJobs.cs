#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._WG.Numob;
using Content.Server._WG.Numob.HTN;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;
using Content.Server.NPC.HTN;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._WG.NpcCrew;

public sealed partial class WGCrewLifeTest
{
    [Test]
    public async Task AirAndBreakPlansFromCrewRoot()
    {
        var scene = await Setup();
        var server = scene.Pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var owner = Crewman(em, scene, "WGCrewDeckhand");
            var htn = em.GetComponent<HTNComponent>(owner);
            var jobs = em.System<MobJobSystem>();
            var air = em.EnsureComponent<MobEvaComponent>(owner);
            var timing = server.ResolveDependency<IGameTiming>();
            var source = em.SpawnAttachedTo("OxygenTankFilled", scene.Origin);
            Assert.That(htn.RootTask.Task, Is.EqualTo("WGCrewCompound"));

            HTNPlan Plan()
            {
                jobs.Invalidate(owner);
                var plan = new HTNPlanJob(1, server.ResolveDependency<IPrototypeManager>(), htn.RootTask,
                    htn.Blackboard.ShallowClone(), null);
                for (var i = 0; i < 50 && plan.Status is JobStatus.Pending or JobStatus.Paused; i++)
                    plan.Run();
                Assert.That(plan.Exception, Is.Null);
                Assert.That(plan.Status, Is.EqualTo(JobStatus.Finished));
                Assert.That(plan.Result, Is.Not.Null);
                return plan.Result!;
            }

            foreach (var stage in new[] { MobEvaStage.SafeAir, MobEvaStage.Spare, MobEvaStage.Refill })
            {
                air.Errand = stage;
                air.Source = stage == MobEvaStage.SafeAir ? null : source;
                air.Destination = scene.Origin;
                air.ErrandRevision++;
                air.ErrandUntil = timing.CurTime + TimeSpan.FromMinutes(1);
                var plan = Plan();
                Assert.That(plan.Tasks.Any(task => task.Operator is MobPickJobGoalOperator), Is.True, stage.ToString());
                Assert.That(plan.Tasks.Last().Operator, Is.TypeOf<MobJobStepOperator>());
                Assert.That(plan.Effects.Any(e => e?.GetValueOrDefault(NumobBlackboard.JobGoalStage) as string == stage.ToString()));
            }

            em.DeleteEntity(source);
            Assert.That(Plan().Tasks.Any(task => task.Operator is MobJobStepOperator), Is.False);
            jobs.Jobs["MobEva"].GoalUnreachable(owner, MobJobFailure.NoPath);
            Assert.That(air.Errand, Is.EqualTo(MobEvaStage.None));

            var seat = em.SpawnAttachedTo("Chair", scene.Origin);
            var worker = em.EnsureComponent<MobWorkerComponent>(owner);
            Assert.That(em.System<MobWorkBoardSystem>().TryStartBreak((owner, worker)));
            var wait = Plan().Tasks.Select(t => t.Operator).ToList();
            Assert.That(wait.FindIndex(op => op is MobSitOperator), Is.GreaterThanOrEqualTo(0));
            Assert.That(wait.FindIndex(op => op is MobWaitOperator), Is.GreaterThan(wait.FindIndex(op => op is MobSitOperator)));
            Assert.That(em.System<MobErrandSystem>().Claimant(seat), Is.Null);
        });
        await scene.Pair.CleanReturnAsync();
    }

    [Test]
    public async Task SharedPostsAndMealCleanup()
    {
        var scene = await Setup();
        var em = scene.Pair.Server.EntMan;
        await scene.Pair.Server.WaitAssertion(() =>
        {
            var first = Crewman(em, scene, "WGCrewDeckhand");
            var second = Crewman(em, scene, "WGCrewDeckhand", 1);
            var third = Crewman(em, scene, "WGCrewDeckhand", 2);
            var post = em.SpawnAttachedTo("WGCivilianDesk", scene.Origin);
            var claims = em.System<MobErrandSystem>();
            bool Take(EntityUid mob, int priority, int revision) =>
                claims.TryClaim(mob, post, MobClaimPurpose.Workplace, priority, revision: revision, capacity: 2);
            Assert.That(Take(first, 1, 1));
            Assert.That(Take(second, 2, 1));
            Assert.That(Take(third, 1, 1), Is.False);
            Assert.That(Take(third, 3, 1));
            Assert.That(claims.Occupied(post), Is.EqualTo(2));
            Assert.That(Take(first, 4, 2));
            claims.Release(first, post, 1);
            Assert.That(claims.Owns(first, post, MobClaimPurpose.Workplace, 2));
            Assert.That(claims.Owns(third, post, MobClaimPurpose.Workplace, 1));
            Assert.That(claims.Occupied(post), Is.EqualTo(2));

            var hands = em.System<SharedHandsSystem>();
            var tool = em.SpawnAttachedTo("Wrench", scene.Origin);
            var wrapper = em.SpawnAttachedTo("FoodPacketChipsTrash", scene.Origin);
            Assert.That(hands.TryPickupAnyHand(first, tool));
            Assert.That(hands.TryPickupAnyHand(first, wrapper));
            var board = em.GetComponent<HTNComponent>(first).Blackboard;
            board.SetValue(NumobBlackboard.Meal, tool);
            var cleanup = new MobDisposeMealOperator();
            cleanup.Initialize(em.EntitySysManager);
            Assert.That(cleanup.Update(board, 0), Is.EqualTo(HTNOperatorStatus.Finished));
            Assert.That(hands.IsHolding(first, tool, out _));
            Assert.That(hands.IsHolding(first, wrapper, out _), Is.False);
            Assert.That(board.ContainsKey(NumobBlackboard.Meal), Is.False);
        });
        await scene.Pair.CleanReturnAsync();
    }
}

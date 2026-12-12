#nullable enable
using System.Linq;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Server._WG.Fauna;
using Content.Server._WG.Numob;
using Content.Server.Fluids.EntitySystems;
using Content.Server.NPC.HTN;
using Content.Shared.Chemistry.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>Exercise the example prototypes and per-mob progress on a real grid.</summary>
[TestFixture]
public sealed class NumobPatternTest
{
    [TestCase("WGTimidGoat")]
    [TestCase("WGMobCivilian")]
    public async Task FlightAndRecovery(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();
        await NumobTestKit.StayAwake(pair, async () =>
        {
            await server.WaitPost(() => NumobTestKit.Floor(pair, map, 18, 12, gravity: true));
            await server.WaitRunTicks(2);
            EntityUid mob = default, threat = default;
            await server.WaitAssertion(() =>
            {
                NumobTestKit.FillAir(pair, map);
                mob = em.SpawnAttachedTo(prototype, NumobTestKit.Tile(map, 6, 6));
                // Isolate fear from the pressure escape that a newly laid test floor can trigger.
                em.RemoveComponent<MobHazardComponent>(mob);
                em.System<NumobDebugSystem>().Watch(mob, true);
            });

            await server.WaitRunTicks(2 * timing.TickRate);
            await server.WaitAssertion(() =>
            {
                var wary = em.GetComponent<MobWaryComponent>(mob);
                Assert.That(wary.State, Is.EqualTo(MobWaryState.Calm));
                Assert.That(em.GetComponent<HTNComponent>(mob).Plan, Is.Not.Null);
                wary.HoldTime = TimeSpan.FromSeconds(2);
                threat = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 5, 6));
                var at = em.System<SharedTransformSystem>().GetMapCoordinates(threat);
                em.System<MobWarySystem>().Startle((mob, wary), threat, at, true, false);
                Assert.That(wary.State, Is.EqualTo(MobWaryState.Flee));
            });

            await server.WaitRunTicks(timing.TickRate);
            await server.WaitAssertion(() =>
            {
                var debug = em.System<NumobDebugSystem>();
                Assert.That(debug.Explain(mob), Is.EqualTo(debug.Explain(mob)));
                var plan = em.GetComponent<HTNComponent>(mob).Plan;
                Assert.That(plan?.Tasks.Any(t => t.Operator.GetType().Name is "MobPickBoltOperator" or "MobCowerOperator"
                    or "MobPickFleeOperator") == true || em.GetComponent<MobWaryComponent>(mob).State == MobWaryState.Hold,
                    Is.True, debug.Describe((mob, em.GetComponent<NumobComponent>(mob))));
                em.DeleteEntity(threat);
            });
            await server.WaitRunTicks(9 * timing.TickRate);
            await server.WaitAssertion(() =>
            {
                Assert.That(em.GetComponent<MobWaryComponent>(mob).State, Is.EqualTo(MobWaryState.Calm));
                Assert.That(em.GetComponent<HTNComponent>(mob).Plan, Is.Not.Null);
                em.System<NumobDebugSystem>().Watch(mob, false);
            });
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EscapeRespectsTreatment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 6, 6, gravity: true);
            var mob = NumobTestKit.Mob(em, "WGMobCivilian", NumobTestKit.Tile(map, 2, 2));
            em.RemoveComponent<MobHazardComponent>(mob);
            var doctor = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 2, 3));
            var chair = em.SpawnAttachedTo("Chair", NumobTestKit.Tile(map, 2, 2));
            var buckle = em.System<SharedBuckleSystem>();
            Assert.That(buckle.TryBuckle(mob, mob, chair, popup: false));
            var board = em.GetComponent<HTNComponent>(mob).Blackboard;
            var free = new MobFreeOperator();
            free.Initialize(em.EntitySysManager);
            bool Needed() => free.Plan(board, default).GetAwaiter().GetResult().Valid;
            Assert.That(Needed(), Is.False);
            em.GetComponent<MobWaryComponent>(mob).State = MobWaryState.Flee;
            var claims = em.System<MobErrandSystem>();
            Assert.That(claims.TryClaim(doctor, mob, MobClaimPurpose.Treatment));
            Assert.That(Needed(), Is.False);
            claims.Release(doctor, mob);
            Assert.That(Needed());
            free.Update(board, 0);
            Assert.That(em.GetComponent<BuckleComponent>(mob).BuckledTo, Is.Null);
            var pulling = em.System<PullingSystem>();
            Assert.That(pulling.TryStartPull(doctor, mob));
            Assert.That(Needed());
            free.Update(board, 0);
            Assert.That(em.GetComponent<PullableComponent>(mob).BeingPulled, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScriptedDragonWaitsForRecovery()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();
        await NumobTestKit.StayAwake(pair, async () =>
        {
            await server.WaitPost(() => NumobTestKit.Floor(pair, map, 14, 8, gravity: true));
            await server.WaitRunTicks(2);
            EntityUid dragon = default, visitor = default;
            await server.WaitAssertion(() =>
            {
                NumobTestKit.FillAir(pair, map);
                dragon = em.SpawnAttachedTo("WGPatternDragon", NumobTestKit.Tile(map, 3, 3));
                visitor = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 9, 3));
                NumobTestKit.Freeze(em, timing, dragon, visitor);
                em.GetComponent<MobSensesComponent>(dragon).AlertLevel = MobAlertLevel.Engaged;
                Assert.That(em.GetComponent<NumobComponent>(dragon).ActiveTraits.Any(t => t.Id == "WGScriptedAbilities"));
            });

            var state = em.GetComponent<MobPatternComponent>(dragon);
            for (var i = 0; i < 80 && state.Target == null; i++)
                await server.WaitRunTicks(3);

            await server.WaitAssertion(() =>
            {
                Assert.That(state.Target, Is.EqualTo(visitor), em.System<NumobDebugSystem>().Describe((dragon, em.GetComponent<NumobComponent>(dragon))));
                Assert.That(state.Step, Is.EqualTo(1));
                var fire = em.GetComponent<FaunaProjectileBurstComponent>(dragon).FireAt;
                Assert.That(fire, Is.Not.Null);
                Assert.That(state.Ready, Is.GreaterThan(fire!.Value));
                em.GetComponent<MobSensesComponent>(dragon).NextSense = TimeSpan.Zero;
                em.DeleteEntity(visitor);
            });

            await server.WaitRunTicks(5 * timing.TickRate);
            await server.WaitAssertion(() =>
            {
                Assert.That(em.GetComponent<FaunaAbilitiesComponent>(dragon).HoldUntil, Is.EqualTo(TimeSpan.Zero));
                Assert.That(em.GetComponent<FaunaProjectileBurstComponent>(dragon).FireAt, Is.Null);
                Assert.That(state.Ready, Is.LessThan(timing.CurTime));
            });
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PatternStateAndPhaseOrder()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var a = NumobTestKit.Mob(em, "WGPatternDragon", map.GridCoords, awake: true);
            var b = NumobTestKit.Mob(em, "WGPatternDragon", map.GridCoords, awake: true);
            var target = em.SpawnEntity("MobHuman", map.GridCoords);
            var state = em.GetComponent<MobPatternComponent>(a);
            var other = em.GetComponent<MobPatternComponent>(b);
            var system = em.System<MobPatternSystem>();
            NumobTestKit.Freeze(em, server.ResolveDependency<IGameTiming>(), a, target);
            state.Phases[0].Steps[0].Actions.Clear();
            Assert.That(other.Phases[0].Steps[0].Actions.Count, Is.EqualTo(1));
            Assert.That(system.Tick(a, target, true), Is.EqualTo(HTNOperatorStatus.Continuing));
            Assert.That(state.Target, Is.Null);
            system.Tick(a, target, false);
            Assert.That(state.Step, Is.EqualTo(1));
            Assert.That(other.Step, Is.Zero);
            state.Phases.Add(new MobPatternPhase { HealthAtMost = 1, Steps = { new MobPatternStep() } });
            state.Phases.Add(new MobPatternPhase { Signal = "final", Loop = false, Steps = { new MobPatternStep() } });
            Assert.That(system.Phase((a, state)), Is.EqualTo(2));
            var signal = new MobPatternSignalEvent("final");
            em.EventBus.RaiseLocalEvent(a, ref signal);
            Assert.That(system.Phase((a, state)), Is.EqualTo(3));
            system.Tick(a, target, false);
            Assert.That(state.Phase, Is.Zero, "A transition interrupted recovery.");
            state.Ready = TimeSpan.Zero;
            system.Tick(a, target, false);
            state.Signal = null;
            Assert.That(system.Phase((a, state)), Is.EqualTo(3));
            Assert.That(system.Tick(a, target, false), Is.EqualTo(HTNOperatorStatus.Failed));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CleanerResumesRoute()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await NumobTestKit.StayAwake(pair, async () =>
        {
            await server.WaitPost(() => NumobTestKit.Floor(pair, map, 11, 9, gravity: true));
            await server.WaitRunTicks(2);
            EntityUid bot = default, spill = default;
            await server.WaitAssertion(() =>
            {
                NumobTestKit.FillAir(pair, map);
                bot = em.SpawnAttachedTo("WGRouteCleaner", NumobTestKit.Tile(map, 2, 2));
                em.GetComponent<MobPatrolComponent>(bot).Route[1].Wait = TimeSpan.FromMinutes(1);
            });
            var route = em.GetComponent<MobPatrolComponent>(bot);
            for (var i = 0; i < 120 && (route.Index == 0 || route.LeaveAt == TimeSpan.Zero); i++)
                await server.WaitRunTicks(6);
            await server.WaitAssertion(() =>
            {
                Assert.That(route.Index, Is.EqualTo(1));
                Assert.That(route.LeaveAt, Is.GreaterThan(TimeSpan.Zero));
                Assert.That(route.Origin.EntityId, Is.EqualTo(map.Grid.Owner));
                Assert.That(server.System<PuddleSystem>().TrySpillAt(NumobTestKit.Tile(map, 4, 5),
                    new Solution("Blood", 5), out spill, sound: false));
            });
            for (var i = 0; i < 120 && !em.Deleted(spill); i++)
                await server.WaitRunTicks(5);
            await server.WaitAssertion(() =>
            {
                Assert.That(em.Deleted(spill), Is.True, "Service did not finish.");
                route.LeaveAt = server.ResolveDependency<IGameTiming>().CurTime;
                Assert.That(route.Index, Is.EqualTo(1));
            });
            for (var i = 0; i < 120 && route.Index == 1; i++)
                await server.WaitRunTicks(5);
            await server.WaitAssertion(() =>
            {
                Assert.That(route.Index, Is.EqualTo(2));
                em.System<MobPatrolSystem>().Advance(route, true);
                Assert.That(route.Index, Is.EqualTo(1));
                route.Mode = MobPatrolMode.Random;
                em.System<MobPatrolSystem>().Advance(route, true);
                Assert.That(route.Index, Is.Not.EqualTo(1));
            });
        });
        await pair.CleanReturnAsync();
    }
}

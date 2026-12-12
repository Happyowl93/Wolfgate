using System.Collections.Generic;
using Content.Server._WG.Numob.HTN;
using Content.Server._WG.Numob;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.Whitelist;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>
/// A find whose whitelist names several components finds a thing with any of them, and only a plan that failed sets
/// its thing aside: one cut off by a fight or a command leaves it free.
/// </summary>
[TestFixture]
[TestOf(typeof(MobFindEntityOperator))]
public sealed class NumobErrandTest
{
    [Test]
    public async Task FindTakesAnyComponentAndRejectsOnlyOnFailureTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var errands = entMan.System<MobErrandSystem>();
            var mob = entMan.SpawnEntity("MobCow", map.GridCoords);
            entMan.EnsureComponent<NumobComponent>(mob);
            // Nothing on the map has the first component, so only the second can match.
            var sheet = entMan.SpawnEntity("SheetSteel1", map.GridCoords);

            var find = new MobFindEntityOperator
            {
                Whitelist = new EntityWhitelist { Components = new[] { "ExplodeOnTrigger", "Stack" } },
                Placement = MobFindPlacement.Loose,
                Reject = TimeSpan.FromSeconds(30),
                Key = "WGTestFind",
                CoordinatesKey = "WGTestFindCoordinates",
            };
            IoCManager.InjectDependencies(find);
            find.Initialize(entMan.EntitySysManager);

            var blackboard = entMan.GetComponent<HTNComponent>(mob).Blackboard;
            var (valid, effects) = find.Plan(blackboard, default).GetAwaiter().GetResult();
            Assert.That(valid, "the find skipped a thing with the whitelist's second component");
            Assert.That(effects![find.Key], Is.EqualTo(sheet));

            blackboard.SetValue(find.Key, sheet);
            find.PlanShutdown(blackboard);
            Assert.That(errands.Free(mob, sheet), "a plan cut off set its thing aside");

            blackboard.SetValue(find.Key, sheet);
            blackboard.SetValue(NumobBlackboard.PlanFailed, true);
            find.PlanShutdown(blackboard);
            blackboard.Remove<bool>(NumobBlackboard.PlanFailed);
            Assert.That(errands.Free(mob, sheet), Is.False, "a failed plan did not set its thing aside");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// One registry holds every mob claim: a cover tile one mob claims is taken for the others and shows in their
    /// spacing, a medic-style claim lasts until released, and a decision another module names is logged and counted.
    /// </summary>
    [Test]
    public async Task OneRegistryHoldsTileAndHeldClaimsTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var errands = entMan.System<MobErrandSystem>();
            var numob = entMan.System<NumobSystem>();
            var first = entMan.SpawnEntity("MobCow", map.GridCoords);
            var second = entMan.SpawnEntity("MobCow", map.GridCoords);
            var patient = entMan.SpawnEntity("SheetSteel1", map.GridCoords);
            var grid = map.Grid.Owner;
            var tile = new Vector2i(2, 0);

            errands.ClaimTile(first, grid, tile, TimeSpan.FromSeconds(6));
            Assert.That(errands.TileClaimedByOther(second, grid, tile), "another mob's cover tile read as free");
            Assert.That(errands.TileClaimedByOther(first, grid, tile), Is.False, "a mob was kept off its own tile");

            var avoid = new List<System.Numerics.Vector2>();
            errands.AddOtherTileClaims(second, grid, new System.Numerics.Vector2(0.5f, 0.5f), 5f, avoid);
            Assert.That(avoid, Has.Count.EqualTo(1), "another mob's claimed tile was left out of the spacing");
            avoid.Clear();
            errands.AddOtherTileClaims(first, grid, new System.Numerics.Vector2(0.5f, 0.5f), 5f, avoid);
            Assert.That(avoid, Is.Empty, "a mob spaced itself from its own tile");

            errands.ClaimUntilReleased(first, patient);
            Assert.That(errands.Claimant(patient), Is.EqualTo(first));
            errands.ClaimUntilReleased(second, patient);
            Assert.That(errands.Claimant(patient), Is.EqualTo(first), "a held claim was taken without a release");
            errands.Release(first, patient);
            Assert.That(errands.Claimant(patient), Is.Null, "a released claim still stood");

            var ai = entMan.EnsureComponent<NumobComponent>(first);
            numob.Log(first, "WGTestDecision");
            numob.Log(first, MobDecisionKind.Patrol);
            Assert.That(ai.Counts.GetValueOrDefault("WGTestDecision"), Is.EqualTo(1), "a named decision was not counted");
            Assert.That(ai.Counts.GetValueOrDefault(nameof(MobDecisionKind.Patrol)), Is.EqualTo(1));
        });

        await pair.CleanReturnAsync();
    }
}

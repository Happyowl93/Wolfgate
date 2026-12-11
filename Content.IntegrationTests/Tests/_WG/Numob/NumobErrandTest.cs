using Content.Server._WG.Numob.HTN;
using Content.Server._WG.Numob;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Errands;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.Whitelist;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;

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
}

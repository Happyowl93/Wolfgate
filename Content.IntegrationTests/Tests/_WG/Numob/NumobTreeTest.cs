using System.Collections.Generic;
using System.Linq;
using Content.Server._WG.Numob;
using Content.Server._WG.Numob.HTN;
using Content.Server._WG.Numob.HTN.Preconditions;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators;
using Content.Server._WG.Numob.HTN.PrimitiveTasks.Operators.Points;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared._WG.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>
/// A family can run its own root, every numob node says which components it needs, the family roots only hold
/// branches their traits can run, and the cooldown and chance nodes behave.
/// </summary>
[TestFixture]
[TestOf(typeof(NumobRequirementsSystem))]
public sealed class NumobTreeTest
{
    // A cow: in the Livestock family, which has its own root.
    private const string Livestock = "MobCow";
    private const string LivestockRoot = "WGNumobLivestockCompound";

    [Test]
    public async Task FamilyRunsItsOwnRootTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var cfg = server.ResolveDependency<IConfigurationManager>();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var mob = entMan.SpawnEntity(Livestock, map.GridCoords);
            var htn = entMan.GetComponent<HTNComponent>(mob);
            var root = htn.RootTask.Task;
            var ai = entMan.EnsureComponent<NumobComponent>(mob);

            Assert.Multiple(() =>
            {
                Assert.That(ai.ActiveFamily?.Id, Is.EqualTo("Livestock"), "the cow is not livestock");
                Assert.That(ai.ActiveRoot?.Id, Is.EqualTo(LivestockRoot), "the family root was not chosen");
                Assert.That(htn.RootTask.Task, Is.EqualTo(LivestockRoot), "the family root was not swapped in");
            });

            cfg.SetCVar(NumobCVars.NumobEnabled, false);
            try
            {
                Assert.That(htn.RootTask.Task, Is.EqualTo(root), "the original root task was not restored");
            }
            finally
            {
                cfg.SetCVar(NumobCVars.NumobEnabled, true);
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FamilyRootsAreLiveTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var requirements = server.EntMan.System<NumobRequirementsSystem>();
            Assert.That(requirements.Validate(), Is.Empty, "a family root has branches its traits can't run");

            // Every branch of the default root is one some mob can run, and a mob with nothing runs few of them.
            var all = server.EntMan.ComponentFactory.AllRegisteredTypes
                .Select(t => server.EntMan.ComponentFactory.GetComponentName(t))
                .ToHashSet();
            var problems = new List<string>();
            requirements.CheckRoot(NumobSystem.DefaultRoot.Id, all, problems, "Every component");
            Assert.That(problems, Is.Empty, "the default root has a branch nothing can run");

            requirements.CheckRoot(NumobSystem.DefaultRoot.Id, new HashSet<string>(), problems, "No component");
            Assert.That(problems, Is.Not.Empty, "a mob with no components could run every branch");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public void EveryNodeDeclaresRequirementsTest()
    {
        // Every Wolfgate node, so the family checks know what crew, intent, trader and other trees need too. Only
        // numob's own operators must be MobOperators, which refuse to plan without what they need.
        var nodes = typeof(NumobSystem).Assembly.GetTypes()
            .Where(t => !t.IsAbstract
                && t.Namespace?.StartsWith("Content.Server._WG") == true
                && (typeof(HTNPrecondition).IsAssignableFrom(t) || typeof(HTNOperator).IsAssignableFrom(t)))
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(nodes, Is.Not.Empty);
            foreach (var node in nodes)
            {
                Assert.That(NumobRequirements.Declares(node), $"{node.Name} does not say which components it needs");
                if (typeof(HTNOperator).IsAssignableFrom(node) && node.Namespace!.StartsWith("Content.Server._WG.Numob"))
                    Assert.That(typeof(MobOperator).IsAssignableFrom(node), $"{node.Name} is not a MobOperator");
            }
        });
    }

    [Test]
    public async Task OperatorNeedsItsComponentsTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var blackboard = Blackboard(entMan.SpawnEntity(null, map.GridCoords));

            // Bolt needs senses, which a bare entity lacks.
            var bolt = new MobPickBoltOperator();
            bolt.Initialize(entMan.EntitySysManager);
            var (valid, effects) = bolt.Plan(blackboard, default).GetAwaiter().GetResult();
            Assert.Multiple(() =>
            {
                Assert.That(valid, Is.False, "the operator planned without its components");
                Assert.That(effects, Is.Null);
            });
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CooldownTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var timing = server.ResolveDependency<IGameTiming>();
            var blackboard = Blackboard(entMan.SpawnEntity(null, map.GridCoords));

            var cooldown = new MobCooldownPrecondition { Key = "TestCooldown" };
            cooldown.Initialize(entMan.EntitySysManager);
            var start = new MobStartCooldownOperator
            {
                Key = "TestCooldown",
                Min = TimeSpan.FromSeconds(10),
                Max = TimeSpan.FromSeconds(20),
            };
            start.Initialize(entMan.EntitySysManager);

            Assert.That(cooldown.IsMet(blackboard), "a cooldown that never started blocks");

            var (valid, effects) = start.Plan(blackboard, default).GetAwaiter().GetResult();
            Assert.That(valid, "starting a cooldown did not plan");
            var until = (TimeSpan) effects![start.Key];
            Assert.That(until - timing.CurTime, Is.InRange(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)));

            blackboard.SetValue(start.Key, until);
            Assert.That(cooldown.IsMet(blackboard), Is.False, "a running cooldown did not block");

            blackboard.SetValue(start.Key, timing.CurTime - TimeSpan.FromSeconds(1));
            Assert.That(cooldown.IsMet(blackboard), "an ended cooldown still blocks");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ChanceTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var blackboard = Blackboard(entMan.SpawnEntity(null, map.GridCoords));
            var never = new MobChancePrecondition { Chance = 0f };
            var always = new MobChancePrecondition { Chance = 1f };
            never.Initialize(entMan.EntitySysManager);
            always.Initialize(entMan.EntitySysManager);

            for (var i = 0; i < 50; i++)
            {
                Assert.That(never.IsMet(blackboard), Is.False, "a chance of 0 passed");
                Assert.That(always.IsMet(blackboard), "a chance of 1 failed");
            }
        });

        await pair.CleanReturnAsync();
    }

    private static NPCBlackboard Blackboard(EntityUid owner)
    {
        var blackboard = new NPCBlackboard();
        blackboard.SetValue(NPCBlackboard.Owner, owner);
        return blackboard;
    }
}

using System.Linq;
using Content.Server._WG.Numob;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.Zombies;
using Content.Shared._WG.CCVar;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>
/// Turning numob off, a death and zombifying on death leave a mob as its prototype made it.
/// </summary>
[TestFixture]
[TestOf(typeof(NumobSystem))]
public sealed class NumobLifecycleTest
{
    // An NF mercenary: its blackboard sets NavInteract, and the Humanoid trait adds MobDoorUse it lacks.
    private const string Mob = "MobMercenarySoldierPistol";

    // A xeno: in the Xenos family, without the senses its Animal trait adds.
    private const string Animal = "MobXeno";

    [Test]
    public async Task TurningOffRestoresPrototypeStateTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var cfg = server.ResolveDependency<IConfigurationManager>();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var mob = entMan.SpawnEntity(Mob, map.GridCoords);
            var htn = entMan.GetComponent<HTNComponent>(mob);
            var root = htn.RootTask.Task;
            var before = Components(entMan, mob);

            var ai = entMan.AddComponent<NumobComponent>(mob);
            Assert.Multiple(() =>
            {
                Assert.That(ai.Live, Is.True, "the mob did not activate");
                Assert.That(ai.AddedComponents, Does.Contain("MobDoorUse"), "the Humanoid trait added no door use");
                Assert.That(ai.ActiveRoot?.Id, Is.EqualTo(NumobSystem.DefaultRoot.Id), "the default root was not chosen");
                Assert.That(htn.RootTask.Task, Is.EqualTo(ai.ActiveRoot?.Id), "the root task was not swapped");
            });

            cfg.SetCVar(NumobCVars.NumobEnabled, false);
            try
            {
                Assert.Multiple(() =>
                {
                    Assert.That(htn.RootTask.Task, Is.EqualTo(root), "the original root task was not restored");
                    AssertNavInteract(htn);
                    // Numob stays, and so does the inventory, which keeps the mob's real items.
                    Assert.That(Components(entMan, mob).Except(before).Except(new[] { "Numob", "MobInventory" }),
                        Is.Empty, "trait components were left on the mob");
                });
            }
            finally
            {
                cfg.SetCVar(NumobCVars.NumobEnabled, true);
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeathRestoresNavInteractTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        EntityUid mob = default;

        await server.WaitPost(() =>
        {
            var entMan = server.EntMan;
            mob = entMan.SpawnEntity(Mob, map.GridCoords);
            entMan.AddComponent<NumobComponent>(mob);
            entMan.System<MobStateSystem>().ChangeMobState(mob, MobState.Dead);
        });

        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            var ai = server.EntMan.GetComponent<NumobComponent>(mob);
            Assert.Multiple(() =>
            {
                Assert.That(ai.TraitsApplied, Is.False, "the dead mob kept its traits");
                AssertNavInteract(server.EntMan.GetComponent<HTNComponent>(mob));
            });
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ZombifiedOnDeathStaysActiveTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        EntityUid mob = default;

        await server.WaitPost(() =>
        {
            var entMan = server.EntMan;
            mob = entMan.SpawnEntity(Mob, map.GridCoords);
            entMan.AddComponent<NumobComponent>(mob);

            // Added after Numob, so its handler runs first and turns the mob alive inside the death event.
            entMan.EnsureComponent<ZombifyOnDeathComponent>(mob);
            entMan.System<MobStateSystem>().ChangeMobState(mob, MobState.Dead);
        });

        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            var ai = server.EntMan.GetComponent<NumobComponent>(mob);
            Assert.Multiple(() =>
            {
                Assert.That(server.EntMan.System<MobStateSystem>().IsAlive(mob), Is.True, "the mob did not zombify");
                Assert.That(ai.Live, Is.True, "the zombie was left inactive");
                Assert.That(ai.TraitsApplied, Is.True, "the zombie lost its traits");
                Assert.That(ai.ActiveFamily?.Id, Is.EqualTo("Zombies"), "the zombie kept its living family");
            });
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TurningOffWithoutHtnRemovesTraitsTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var cfg = server.ResolveDependency<IConfigurationManager>();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;

            // Traits go on before the root swap, which a mob without an HTN never gets.
            var mob = entMan.SpawnEntity(Animal, map.GridCoords);
            entMan.RemoveComponent<HTNComponent>(mob);
            entMan.AddComponent<NumobComponent>(mob);
            Assert.That(entMan.HasComponent<MobSensesComponent>(mob), "the Animal trait added no senses");

            cfg.SetCVar(NumobCVars.NumobEnabled, false);
            try
            {
                Assert.That(entMan.HasComponent<MobSensesComponent>(mob), Is.False, "the traits stayed on the mob");
            }
            finally
            {
                cfg.SetCVar(NumobCVars.NumobEnabled, true);
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The mercenary's own NavInteract is back, not removed.</summary>
    private static void AssertNavInteract(HTNComponent htn)
    {
        Assert.That(htn.Blackboard.ContainsKey(NPCBlackboard.NavInteract)
            && htn.Blackboard.GetValue<bool>(NPCBlackboard.NavInteract), Is.True,
            "the prototype's NavInteract was not restored");
    }

    private static string[] Components(IEntityManager entMan, EntityUid uid)
    {
        var factory = entMan.ComponentFactory;
        return entMan.GetComponents(uid).Select(c => factory.GetComponentName(c.GetType())).ToArray();
    }
}

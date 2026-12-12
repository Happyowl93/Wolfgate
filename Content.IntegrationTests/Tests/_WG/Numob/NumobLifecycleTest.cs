using System.Linq;
using Content.Server._WG.Numob;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.Zombies;
using Content.Shared._WG.CCVar;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>
/// <c>wg.npc.numob</c> is read as a mob spawns, a death takes the traits off, zombifying on death and a faction change
/// move the mob to its new family.
/// </summary>
[TestFixture]
[TestOf(typeof(NumobSystem))]
public sealed class NumobLifecycleTest
{
    // An NF mercenary: its blackboard sets NavInteract, and the Humanoid trait adds MobDoorUse it lacks.
    private const string Mob = "MobMercenarySoldierPistol";

    [Test]
    public async Task SwitchIsReadAtSpawnTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var cfg = server.ResolveDependency<IConfigurationManager>();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var before = entMan.SpawnEntity(Mob, map.GridCoords);
            var beforeAi = entMan.AddComponent<NumobComponent>(before);
            Assert.That(beforeAi.Live, Is.True, "Precondition: the mob did not activate");

            cfg.SetCVar(NumobCVars.NumobEnabled, false);
            try
            {
                var mob = entMan.SpawnEntity(Mob, map.GridCoords);
                var htn = entMan.GetComponent<HTNComponent>(mob);
                var root = htn.RootTask.Task;
                var ai = entMan.AddComponent<NumobComponent>(mob);
                Assert.Multiple(() =>
                {
                    Assert.That(ai.Live, Is.False, "a mob that spawned with numob off runs it");
                    Assert.That(ai.TraitsApplied, Is.False, "a mob that spawned with numob off got traits");
                    Assert.That(htn.RootTask.Task, Is.EqualTo(root), "a mob that spawned with numob off lost its root");
                    Assert.That(beforeAi.Live, Is.True, "turning numob off stopped a mob that spawned with it on");
                    Assert.That(entMan.GetComponent<HTNComponent>(before).RootTask.Task, Is.EqualTo(beforeAi.ActiveRoot?.Id),
                        "turning numob off swapped a running mob's root");
                });

                cfg.SetCVar(NumobCVars.NumobEnabled, true);
                Assert.Multiple(() =>
                {
                    Assert.That(ai.Live, Is.False, "turning numob on took a mob that spawned with it off");
                    Assert.That(htn.RootTask.Task, Is.EqualTo(root), "turning numob on swapped the root");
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
    public async Task DeathRemovesTraitsTest()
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
                Assert.That(server.EntMan.HasComponent<MobDoorUseComponent>(mob), Is.False, "the dead mob kept a trait component");
                Assert.That(ai.Live, Is.False, "the dead mob counts as live");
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
                Assert.That(server.EntMan.GetComponent<HTNComponent>(mob).RootTask.Task, Is.EqualTo(ai.ActiveRoot?.Id),
                    "the zombie kept the root zombifying gave it");
            });
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FactionChangeMovesFamilyTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var factions = entMan.System<NpcFactionSystem>();
            var families = entMan.System<MobFamilySystem>();
            var mob = entMan.SpawnEntity(Mob, map.GridCoords);
            var ai = entMan.AddComponent<NumobComponent>(mob);
            var family = ai.ActiveFamily;
            var original = entMan.GetComponent<NpcFactionMemberComponent>(mob).Factions.ToHashSet();
            Assert.That(family?.Id, Is.Not.EqualTo("Zombies"), "Precondition: the mercenary is no zombie");

            factions.ClearFactions(mob, false);
            factions.AddFaction(mob, "Zombie");
            families.Reresolve(mob);
            Assert.Multiple(() =>
            {
                Assert.That(ai.ActiveFamily?.Id, Is.EqualTo("Zombies"), "the mob kept its old family");
                Assert.That(ai.Live, Is.True, "the mob stopped running numob");
                Assert.That(entMan.HasComponent<MobDoorUseComponent>(mob), Is.False, "the old family's traits stayed");
            });

            factions.ClearFactions(mob, false);
            factions.AddFactions(mob, original);
            families.Reresolve(mob);
            Assert.Multiple(() =>
            {
                Assert.That(ai.ActiveFamily, Is.EqualTo(family), "the mob did not go back to its family");
                Assert.That(entMan.HasComponent<MobDoorUseComponent>(mob), Is.True, "its family's traits did not come back");
                Assert.That(entMan.GetComponent<HTNComponent>(mob).RootTask.Task, Is.EqualTo(ai.ActiveRoot?.Id),
                    "the root does not follow the family");
            });
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>The mercenary's own NavInteract is still set.</summary>
    private static void AssertNavInteract(HTNComponent htn)
    {
        Assert.That(htn.Blackboard.ContainsKey(NPCBlackboard.NavInteract)
            && htn.Blackboard.GetValue<bool>(NPCBlackboard.NavInteract), Is.True,
            "the prototype's NavInteract was removed");
    }
}

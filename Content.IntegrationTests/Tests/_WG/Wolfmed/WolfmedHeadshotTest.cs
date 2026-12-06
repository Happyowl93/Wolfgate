using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._WG.Wolfmed.Scenarios;
using Content.Shared._Onyx.Wounds;
using Content.Shared._WG.Wolfmed.Body;
using Content.Shared._WG.Wolfmed.Life;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._WG.Wolfmed;

/// <summary>
/// The 12-05 gunfight feedback: how many hits of a round, after armour, a brain and a torso take on the shipped
/// numbers. A headshot's bite follows the round, so a pistol, a DMR and a round through armour no longer kill alike.
/// </summary>
[TestFixture]
public sealed class WolfmedHeadshotTest : WolfmedGameTest
{
    /// <summary>Headshots of one Piercing value until the brain fails, reach wear included.</summary>
    [TestCase(24f, 7, Description = "9mm FMJ, unarmoured")]
    [TestCase(36f, 4, Description = "7.62x51 FMJ, unarmoured")]
    [TestCase(16.8f, 11, Description = "9mm FMJ through armour that stops 30%")]
    [TestCase(12f, 23, Description = "9mm FMJ through armour that stops 50%")]
    public async Task HeadshotsToBrainDeathTest(float piercing, int expected)
    {
        var server = Pair.Server;
        await server.WaitIdleAsync();
        var entities = server.ResolveDependency<IEntityManager>();
        var map = await CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var body = entities.SpawnEntity("MobHuman", map.GridCoords);
            var shooter = entities.SpawnEntity("MobHuman", map.GridCoords);
            var graph = entities.System<SharedBodySystem>();
            var routing = entities.System<WoundDamageRoutingSystem>();
            var head = graph.GetBodyChildrenOfType(body, BodyPartType.Head).Single().Id;
            var brain = graph.GetPartOrgans(head).Single(o => entities.HasComponent<WolfmedBrainComponent>(o.Id)).Id;
            var health = entities.GetComponent<WolfmedOrganComponent>(brain);

            var shots = 0;
            while (health.Health > FixedPoint2.Zero && shots < 100)
            {
                routing.TryApplyPartDamage(body, head, WolfmedScenario.Spec("Piercing", piercing), shooter,
                    ignoreResistances: true);
                shots++;
            }

            Assert.That(shots, Is.EqualTo(expected), $"brain left at {health.Health} after {shots} shots.");
        });
    }

    /// <summary>
    /// A round stripped to the head's line misses a fresh brain; past wolfmed.organ_reach_wear_start the line sinks
    /// and the same round reaches it.
    /// </summary>
    [Test]
    public async Task WornHeadLetsAStrippedRoundThroughTest()
    {
        var server = Pair.Server;
        await server.WaitIdleAsync();
        var entities = server.ResolveDependency<IEntityManager>();
        var map = await CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var body = entities.SpawnEntity("MobHuman", map.GridCoords);
            var shooter = entities.SpawnEntity("MobHuman", map.GridCoords);
            var graph = entities.System<SharedBodySystem>();
            var routing = entities.System<WoundDamageRoutingSystem>();
            var head = graph.GetBodyChildrenOfType(body, BodyPartType.Head).Single().Id;
            var brain = graph.GetPartOrgans(head).Single(o => entities.HasComponent<WolfmedBrainComponent>(o.Id)).Id;
            var health = entities.GetComponent<WolfmedOrganComponent>(brain);
            var max = entities.GetComponent<WolfmedBodyPartComponent>(head).MaxDamage.Float();

            routing.TryApplyPartDamage(body, head, WolfmedScenario.Spec("Piercing", 10f), shooter, ignoreResistances: true);
            Assert.That(health.Health, Is.EqualTo(health.MaxHealth), "a round at a fresh head's line reached the brain.");

            entities.System<Content.Shared._WG.Wolfmed.Compat.WolfmedDamageableSystem>()
                .SetDamage(head, WolfmedScenario.Spec("Blunt", max * 0.95f));
            routing.TryApplyPartDamage(body, head, WolfmedScenario.Spec("Piercing", 10f), shooter, ignoreResistances: true);
            Assert.That(health.Health, Is.LessThan(health.MaxHealth), "a worn head still stopped the round.");
        });
    }

    /// <summary>The torso on wolfmed.organ_hit_cap 3: nine 9mm rounds fail the lungs, eight don't.</summary>
    [Test]
    public async Task TorsoShotsToLungFailureTest()
    {
        var server = Pair.Server;
        await server.WaitIdleAsync();
        var entities = server.ResolveDependency<IEntityManager>();
        var map = await CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var body = entities.SpawnEntity("MobHuman", map.GridCoords);
            var shooter = entities.SpawnEntity("MobHuman", map.GridCoords);
            var graph = entities.System<SharedBodySystem>();
            var routing = entities.System<WoundDamageRoutingSystem>();
            var torso = graph.GetBodyChildrenOfType(body, BodyPartType.Torso).Single().Id;
            var lungs = graph.GetPartOrgans(torso)
                .Single(o => entities.GetComponent<MetaDataComponent>(o.Id).EntityPrototype?.ID == "OrganHumanLungs").Id;
            var health = entities.GetComponent<WolfmedOrganComponent>(lungs);

            for (var i = 0; i < 8; i++)
            {
                routing.TryApplyPartDamage(body, torso, WolfmedScenario.Spec("Piercing", 24f), shooter,
                    ignoreResistances: true);
            }

            Assert.That(health.Health, Is.GreaterThan(FixedPoint2.Zero), "eight rounds failed the lungs.");

            routing.TryApplyPartDamage(body, torso, WolfmedScenario.Spec("Piercing", 24f), shooter,
                ignoreResistances: true);
            Assert.That(health.Health, Is.EqualTo(FixedPoint2.Zero), "nine rounds left the lungs working.");
        });
    }
}

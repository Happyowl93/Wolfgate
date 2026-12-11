#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob;
using Content.Server.NPC.HTN;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._WG.NpcCrew;

public sealed partial class WGCrewTest
{
    /// <summary>A crewman is a numob mob of the Crew family, on his own root, whose morale never makes him give up.</summary>
    [Test]
    public async Task CrewAreNumobMobs()
    {
        var deck = await CreateDeck(new Vector2(80, 0), 5, gravity: true);
        await Server.WaitAssertion(() =>
        {
            var hand = ConvoyCrew(deck, "WGCrewDeckhand", "reavers", new Vector2(1.5f));
            Assert.That(SEntMan.TryGetComponent<NumobComponent>(hand, out var numob), Is.True, "a crewman has no Numob");
            Assert.That(numob!.ActiveFamily?.Id, Is.EqualTo("Crew"));
            Assert.That(SEntMan.GetComponent<HTNComponent>(hand).RootTask.Task, Is.EqualTo("WGCrewCompound"));
            Assert.That(SEntMan.HasComponent<MobSensesComponent>(hand), Is.True, "the Crew traits were not applied");
            Assert.That(SEntMan.GetComponent<MobMoraleComponent>(hand).CanSurrender, Is.False, "crew morale may surrender");
            Assert.That(Server.System<MobCommandSystem>().CanCommand(hand), Is.True, "a crewman can't be commanded");
        });
    }

    /// <summary>
    /// A crewman's senses keep only the hostiles his own rules say to fight, and the one a command sends him after.
    /// </summary>
    [Test]
    public async Task CrewSensesFollowCrewRules()
    {
        var home = await CreateDeck(new Vector2(100, 0), 5, gravity: true);
        var near = await CreateDeck(new Vector2(100, 7), 5, gravity: true);
        await Server.WaitAssertion(() =>
        {
            var weapons = Server.System<WGCrewWeaponSystem>();
            var hand = ConvoyCrew(home, "WGCrewDeckhand", "reavers", new Vector2(1.5f, 4.5f));
            var outside = SEntMan.SpawnAtPosition(Hostile, new EntityCoordinates(near, new Vector2(1.5f, 0.5f)));
            Assert.That(weapons.CanEngage(hand, outside), Is.False, "Precondition: a crew starts nothing off its ship.");

            (List<EntityUid> Hostiles, List<MobKnownHostile> Known) Sense()
            {
                var args = new MobSenseHostilesEvent(new List<EntityUid> { outside },
                    new List<MobKnownHostile> { new() { Uid = outside } });
                SEntMan.EventBus.RaiseLocalEvent(hand, ref args);
                return (args.Hostiles, args.Known);
            }

            var (hostiles, known) = Sense();
            Assert.That(hostiles, Does.Not.Contain(outside), "senses notice a hostile the crewman won't fight");
            Assert.That(known, Is.Empty, "senses keep tracking a hostile the crewman won't fight");

            SEntMan.EnsureComponent<WGCrewOnSightComponent>(home);
            Assert.That(weapons.CanEngage(hand, outside), Is.True, "Precondition: an on-sight hand fires on an enemy he sees.");
            (hostiles, known) = Sense();
            Assert.That(hostiles, Does.Contain(outside), "senses drop a hostile the crewman fights");
            Assert.That(known, Has.Count.EqualTo(1));

            SEntMan.RemoveComponent<WGCrewOnSightComponent>(home);
            var commands = Server.System<MobCommandSystem>();
            Assert.That(commands.Command(hand, MobCommand.Attack(outside)), Is.True, "the attack command was refused");
            (hostiles, known) = Sense();
            Assert.That(hostiles, Does.Contain(outside), "senses drop the target of an attack command");
            Assert.That(known, Has.Count.EqualTo(1));
            commands.Clear(hand);
        });
    }
}

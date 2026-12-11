#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._WG.NpcCrew.Components;
using Content.Server._WG.NpcCrew.Systems;
using Content.Server._WG.Numob;
using Content.Server.Damage.Systems;
using Content.Server.NPC.HTN;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.NpcCrew;
using Content.Shared.Damage;
using Robust.Shared.Configuration;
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

    /// <summary>Crew keep numob with the cvar off, as they have no other fight; other mobs go back to their own root.</summary>
    [Test]
    public async Task CrewKeepNumobWhenItIsOff()
    {
        var deck = await CreateDeck(new Vector2(160, 0), 5, gravity: true);
        await Server.WaitAssertion(() =>
        {
            var hand = ConvoyCrew(deck, "WGCrewDeckhand", "reavers", new Vector2(1.5f));
            var cow = SEntMan.SpawnAtPosition("MobCow", new EntityCoordinates(deck, new Vector2(3.5f)));
            var cowNumob = SEntMan.EnsureComponent<NumobComponent>(cow);
            Assert.That(cowNumob.ActiveFamily?.Id, Is.EqualTo("Livestock"), "Precondition: the cow runs numob");

            var cfg = Server.ResolveDependency<IConfigurationManager>();
            cfg.SetCVar(NumobCVars.NumobEnabled, false);
            try
            {
                Assert.That(SEntMan.GetComponent<NumobComponent>(hand).ActiveFamily?.Id, Is.EqualTo("Crew"), "the crewman left numob");
                Assert.That(SEntMan.HasComponent<MobSensesComponent>(hand), Is.True, "the crewman lost his numob senses");
                Assert.That(cowNumob.ActiveFamily, Is.Null, "the cow kept numob with it off");
                Assert.That(Server.System<NumobSystem>().Running, Is.True, "numob stopped running for the crew");
            }
            finally
            {
                cfg.SetCVar(NumobCVars.NumobEnabled, true);
            }
        });
    }

    /// <summary>A hostile the crewman knows of without seeing it goes into numob's memory where it stands now.</summary>
    [Test]
    public async Task CrewMarkKnownHostilesWhereTheyStand()
    {
        var home = await CreateDeck(new Vector2(140, 0), 5, gravity: true);
        var near = await CreateDeck(new Vector2(140, 7), 5, gravity: true);
        await Server.WaitAssertion(() =>
        {
            var hand = ConvoyCrew(home, "WGCrewDeckhand", "reavers", new Vector2(1.5f, 4.5f));
            var target = SEntMan.SpawnAtPosition(Hostile, new EntityCoordinates(near, new Vector2(1.5f, 0.5f)));
            var commands = Server.System<MobCommandSystem>();
            Assert.That(commands.Command(hand, MobCommand.Attack(target)), Is.True, "the attack command was refused");

            var xforms = Server.System<SharedTransformSystem>();
            xforms.SetCoordinates(target, new EntityCoordinates(near, new Vector2(3.5f, 2.5f)));
            var senses = SEntMan.GetComponent<MobSensesComponent>(hand);
            var args = new MobSenseHostilesEvent(new List<EntityUid>(), senses.Known);
            SEntMan.EventBus.RaiseLocalEvent(hand, ref args);

            var entry = senses.Known.Find(known => known.Uid == target);
            Assert.That(entry, Is.Not.Null, "the target is not in numob's memory");
            var there = xforms.GetMapCoordinates(target).Position;
            Assert.That((entry!.Position.Position - there).Length(), Is.LessThan(0.01f), "numob remembers where the target was");
            commands.Clear(hand);
        });
    }

    /// <summary>
    /// A crewman goes through a closet's door after a hostile that struck him from inside, instead of stopping at the
    /// nearest wall hidden from it.
    /// </summary>
    [Test]
    public async Task CrewHuntThroughDoors()
    {
        var deck = await CreateDeck(new Vector2(160, 0), 11, gravity: true);
        EntityUid hand = default, hostile = default;
        await Server.WaitAssertion(() =>
        {
            FillCrewTestAir(deck);
            // A 4x4 closet in the far corner, its door on the side away from the crewman's straight line to it.
            for (var i = 6; i < 11; i++)
            {
                SEntMan.SpawnAtPosition("WallSolid", new EntityCoordinates(deck, new Vector2(i + 0.5f, 6.5f)));
                if (i != 9)
                    SEntMan.SpawnAtPosition("WallSolid", new EntityCoordinates(deck, new Vector2(6.5f, i + 0.5f)));
            }

            SEntMan.SpawnAtPosition(TestDock, new EntityCoordinates(deck, new Vector2(6.5f, 9.5f)));
            hand = Server.System<WGCrewSystem>().SpawnCrewman(WGCrewRoles.Deckhand,
                new EntityCoordinates(deck, new Vector2(4.5f, 1.5f)), "hunt")!.Value;
            hostile = SEntMan.SpawnAtPosition(Hostile, new EntityCoordinates(deck, new Vector2(9.5f, 7.5f)));
            Server.System<GodmodeSystem>().EnableGodmode(hostile);
            var xforms = Server.System<SharedTransformSystem>();
            Assert.That(Server.System<MobSensesSystem>().CanSee(xforms.GetMapCoordinates(hand), xforms.GetMapCoordinates(hostile)),
                Is.False, "the crewman sees into the closet");
            var punch = new DamageSpecifier { DamageDict = { ["Blunt"] = 5 } };
            Server.System<DamageableSystem>().TryChangeDamage(hand, punch, ignoreResistances: true, origin: hostile);
            Assert.That(Server.System<WGCrewWeaponSystem>().CanEngage(hand, hostile), Is.True, "the struck crewman won't go after the hostile");
        });

        await WaitUntil(() => SEntMan.GetComponent<MobSensesComponent>(hand) is { Hostile: { } seen, LastSeen.Ticks: > 0 } && seen == hostile,
            900, () => $"pos={SEntMan.GetComponent<TransformComponent>(hand).LocalPosition} btr={string.Join(",", SEntMan.GetComponent<HTNComponent>(hand).Plan?.BranchTraversalRecord ?? new())} order={Server.System<MobOrderSystem>().GetOrder(hand)} wait={Server.System<MobOrderSystem>().IsWaiting(hand)} counts={string.Join(" ", SEntMan.GetComponent<NumobComponent>(hand).Counts.Select(c => $"{c.Key}={c.Value}"))} {Describe(hand)}");
        await Server.WaitPost(() => SEntMan.GetComponent<HTNComponent>(hand).Enabled = false);
    }
}

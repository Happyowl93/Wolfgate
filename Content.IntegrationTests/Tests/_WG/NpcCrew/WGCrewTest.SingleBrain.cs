#nullable enable
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Content.Server._WG.Numob;
using Content.Server.NPC.HTN;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._WG.NpcCrew;

/// <summary>
/// Guards the rule that numob alone decides for NPC crew: crew code configures numob through traits, events and jobs,
/// and never picks targets or drives combat and steering beside it.
/// </summary>
public sealed partial class WGCrewTest
{
    // NpcCrew code that adds or strips a combat component is a second brain driving the fight.
    private static readonly Regex CombatWrite = new(
        @"(RemComp|RemCompDeferred|EnsureComp|AddComp)\s*<\s*NPC(Ranged|Melee)CombatComponent\s*>", RegexOptions.Compiled);

    // Steering, pathfinding and combat that branch on crew are crew hooks inside the systems numob drives.
    private static readonly Regex CrewGate = new(@"\bWGCrewComponent\b", RegexOptions.Compiled);
    private static readonly Regex DrivenSystem = new(
        @"partial\s+class\s+(NPCSteeringSystem|NPCCombatSystem|PathfindingSystem)\b", RegexOptions.Compiled);

    /// <summary>No crew code writes combat components, and no steering, pathfinding or combat code branches on crew.</summary>
    [Test]
    public void CrewCodeLeavesCombatAndSteeringToNumob()
    {
        var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "SpaceStation14.slnx")))
            root = root.Parent;
        Assert.That(root, Is.Not.Null, "the repository root was not found");

        var crew = Path.Combine(root!.FullName, "Content.Server", "_WG", "NpcCrew");
        var writers = Directory.EnumerateFiles(crew, "*.cs", SearchOption.AllDirectories)
            .Where(file => CombatWrite.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(root.FullName, file))
            .ToList();
        Assert.That(writers, Is.Empty, "crew code adds or strips NPC combat components; numob's combat compounds own them");

        var server = Path.Combine(root.FullName, "Content.Server");
        var gated = Directory.EnumerateFiles(server, "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file) is var text && DrivenSystem.IsMatch(text) && CrewGate.IsMatch(text))
            .Select(file => Path.GetRelativePath(root.FullName, file))
            .ToList();
        Assert.That(gated, Is.Empty, "steering, pathfinding or combat branch on crew; gate on numob components instead");
    }

    /// <summary>A crewman in a fight goes after numob's hostile and nothing else.</summary>
    [Test]
    public async Task FightingCrewTargetIsNumobsHostile()
    {
        var deck = await CreateDeck(new Vector2(6, 120), 9, gravity: true);
        EntityUid hand = default, hostile = default;
        await Server.WaitAssertion(() =>
        {
            FillCrewTestAir(deck);
            hand = ConvoyCrew(deck, "WGCrewDeckhand", "brain", new Vector2(1.5f));
            SEntMan.GetComponent<HTNComponent>(hand).Enabled = true;
            hostile = SEntMan.SpawnAtPosition(Hostile, new EntityCoordinates(deck, new Vector2(5.5f, 1.5f)));
        });

        var fought = false;
        await StayAwake(async () =>
        {
            for (var i = 0; i < 20; i++)
            {
                await RunTicks(10);
                await Server.WaitAssertion(() =>
                {
                    if (!SEntMan.GetComponent<HTNComponent>(hand).Blackboard.TryGetValue<EntityUid>("Target", out var target, SEntMan))
                        return;

                    fought = true;
                    Assert.That(target, Is.EqualTo(SEntMan.GetComponent<MobSensesComponent>(hand).Hostile),
                        $"the crewman's target is not numob's hostile. {Describe(hand)}");
                });
            }
        });

        Assert.That(fought, Is.True, $"Precondition: the crewman fought the hostile in sight. {Describe(hand)}");
        await Server.WaitPost(() => SEntMan.DeleteEntity(hostile));
    }
}

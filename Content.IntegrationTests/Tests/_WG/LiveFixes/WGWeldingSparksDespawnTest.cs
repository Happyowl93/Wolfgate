#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Goobstation.Tools;
using Content.Shared._Goobstation.Tools.Components;
using Content.Shared.DoAfter;
using Content.Shared.Tools.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.IntegrationTests.Tests._WG.LiveFixes;

/// <summary>Feedback 1821: welding sparks whose do-after never reaches the tool still go away.</summary>
[TestOf(typeof(WeldingSparksSystem))]
public sealed partial class WGWeldingSparksDespawnTest : InteractionTest
{
    [Serializable, NetSerializable]
    private sealed partial class WGSparksTestDoAfterEvent : DoAfterEvent
    {
        public override DoAfterEvent Clone() => this;
    }

    [Test]
    public async Task OrphanedSparksDespawn()
    {
        var tool = ToServer(await PlaceInHands("Screwdriver"));
        var target = ToServer(await SpawnTarget("Grille"));
        var tools = SEntMan.System<SharedToolSystem>();
        EntityUid effect = default;

        await Server.WaitAssertion(() =>
        {
            var sparks = SEntMan.AddComponent<WeldingSparksComponent>(tool);
            Assert.That(tools.UseTool(tool, SPlayer, target, 2f, "Screwing", new WGSparksTestDoAfterEvent()), Is.True);
            Assert.That(sparks.SpawnedEffects, Has.Count.EqualTo(1), "Using the tool spawned no sparks.");
            effect = sparks.SpawnedEffects.Values.Single();

            // A deleted tool never hears that its do-after ended, so nothing else deletes the sparks.
            SEntMan.DeleteEntity(tool);
        });

        await RunSeconds(1f);
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(effect), Is.False, "The sparks went before their weld would end."));

        await RunSeconds(3f);
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(effect), Is.True, "The orphaned sparks outlived their weld."));
    }
}

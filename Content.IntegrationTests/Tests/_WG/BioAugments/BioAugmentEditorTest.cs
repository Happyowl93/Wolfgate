using System.Collections.Generic;
using System.Linq;
using Robust.Shared.Maths;
using Content.Client._WG.Augments.UI;
using Content.Client._WG.BioAugments;
using Content.Server._WG.Augments;
using Content.Server._WG.BioAugments;
using Robust.Shared.GameObjects;
using Content.Shared._WG.Augments;
using Content.Shared._WG.BioAugments;
using Content.Shared.Preferences;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._WG.BioAugments;

/// <summary>Check the combined creator loadout and quote against real client prototypes.</summary>
[TestFixture]
[TestOf(typeof(WGAugmentEditor))]
public sealed class BioAugmentEditorTest
{
    private static IEnumerable<Control> Children(Control parent) =>
        parent.Children.SelectMany(child => new[] { child }.Concat(Children(child)));

    [TestCase(0, "0")]
    [TestCase(1, "0.01")]
    [TestCase(13740 * WGBioReserve.Hundredth, "137.4")]
    [TestCase(13741 * WGBioReserve.Hundredth, "137.41")]
    [TestCase(WGBioReserve.Capacity, "150")]
    public void SerumReadoutUsesAtMostTwoDecimals(int fuel, string expected)
    {
        var reserve = new WGBioReserve { Fuel = fuel };
        Assert.That(reserve.DisplayUnits, Is.EqualTo(expected));
    }

    [Test]
    public void CylinderDistinguishesEmptyAndFullFromPartialAmounts()
    {
        Assert.That(WGBioOverlay.FilledRows(0), Is.Zero);
        Assert.That(WGBioOverlay.FilledRows(1), Is.EqualTo(1));
        Assert.That(WGBioOverlay.FilledRows(WGBioReserve.Capacity / 2), Is.EqualTo(22));
        Assert.That(WGBioOverlay.FilledRows(WGBioReserve.Capacity - 1), Is.EqualTo(43));
        Assert.That(WGBioOverlay.FilledRows(WGBioReserve.Capacity), Is.EqualTo(44));
    }

    [Test]
    public void CylinderClearsHorizontalAndVerticalActions()
    {
        var screen = new UIBox2(100, 50, 1300, 850);
        Assert.That(WGBioOverlay.GaugePosition(screen, new UIBox2(110, 60, 1270, 124), 1).Y, Is.EqualTo(134));
        Assert.That(WGBioOverlay.GaugePosition(screen, new UIBox2(110, 60, 950, 240), 1.5f).Y, Is.EqualTo(255));
        var column = WGBioOverlay.GaugePosition(screen, new UIBox2(110, 115, 176, 760), 1);
        Assert.That(column.X, Is.EqualTo(186));
        Assert.That(column.Y, Is.EqualTo(115));
        Assert.That(WGBioOverlay.GaugePosition(screen, null, 1).Y, Is.EqualTo(60));
    }

    [Test]
    public async Task EditorTracksOnlyTheDeployedSlotAndClearsTemporaryDna()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();
        var player = pair.Player!;
        EntityUid mob = default;
        WGAugmentEditor editor = default!;
        await server.WaitPost(() =>
        {
            mob = server.EntMan.SpawnAtPosition("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(player, mob);
        });
        await pair.RunTicksSync(10);
        await client.WaitAssertion(() =>
        {
            editor = new WGAugmentEditor();
            editor.SetBioSlot(0);
            editor.SetProfile(HumanoidCharacterProfile.DefaultWithSpecies("Human"));
            Assert.That(editor.BioLocked, Is.False, "An attached entity alone is not a deployment.");
        });
        await server.WaitPost(() =>
        {
            server.System<WGAugmentSystem>().Track(player.UserId, new WGAugmentSystem.PlayedCharacter(
                0, EntityUid.Invalid, mob, new(), new()));
            server.System<WGBioAugmentSystem>().AdminEdit(mob,
                new WGBioEdit(WGBioCommand.Add, "WGSecondaryHeart", 1), false);
        });
        await pair.RunTicksSync(20);
        await client.WaitAssertion(() =>
        {
            editor.UpdateLiveBio();
            Assert.That(editor.BioLocked, Is.True);
            Assert.That(Children(editor).OfType<ProgressBar>().Any(), Is.True);
        });
        await server.WaitPost(() => server.System<WGBioAugmentSystem>().AdminEdit(mob,
            new WGBioEdit(WGBioCommand.Clear, "", 0), false));
        await pair.RunTicksSync(20);
        await client.WaitAssertion(() =>
        {
            editor.UpdateLiveBio();
            Assert.That(Children(editor).OfType<ProgressBar>().Any(), Is.False);
            Assert.That(editor.BioLocked, Is.True);
            editor.SetBioSlot(1);
            Assert.That(editor.BioLocked, Is.False);
            editor.Dispose();
        });
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(player, null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ActionTooltipsAndMutationReadout()
    {
        await using var pair = await PoolManager.GetServerClient();
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var proto = client.ResolveDependency<IPrototypeManager>();
            foreach (var power in new[] { "Spines", "Tendril" })
            foreach (var (suffix, bonus) in new[] { ("", 0), ("II", 2), ("III", 4) })
            {
                var range = (power == "Spines" ? 5 : 4) + bonus;
                var action = proto.Index<EntityPrototype>("WGActionBio" + power + suffix);
                Assert.That(action.Description, Does.Contain($"{range} tiles"), action.ID);
                Assert.That(action.Description, Does.Contain("Costs"), action.ID);
            }

            var list = new WGBioScanList();
            list.Populate(new Dictionary<string, int> { ["WGSpineGlands"] = 2 });
            Assert.That(list.Visible, Is.True);
            Assert.That(Children(list).OfType<Label>().Last().Text, Does.Contain("Spine glands").And.Contain("Stage 2"));
            list.Populate(null);
            Assert.That(list.Visible, Is.False);
            Assert.That(list.Children, Is.Empty);
            list.Dispose();
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FullSerumPreviewAndCompatibility()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var proto = client.ResolveDependency<IPrototypeManager>();
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBankBalance(30000)
                .WithBioAugments("Bio:0:8:0:0:WGSecondaryHeart=2", 1001);
            Assert.That(profile.BankedGoo, Is.EqualTo(1000));
            Assert.That(profile.WithBioAugments("", -1).BankedGoo, Is.Zero);
            var editor = new WGAugmentEditor();
            editor.SetProfile(profile);
            Assert.That(Children(editor).OfType<ProgressBar>().Single().Value, Is.EqualTo(WGBioReserve.Capacity));
            Assert.That(Children(editor).OfType<WGAugmentRowButton>().Count(), Is.EqualTo(15));
            Children(editor).OfType<WGAugmentDoll>().Single().Selected = (WGAugmentPlace) WGAugmentSlot.RightArm;
            var draft = profile.WithBioOrder(new() { ["WGSecondaryHeart"] = 3 });
            editor.SetProfile(draft);
            Assert.That(Children(editor).OfType<ProgressBar>().Single().Value, Is.EqualTo(WGBioReserve.Capacity));
            Assert.That(Children(editor).OfType<WGAugmentIcon>().Count(), Is.EqualTo(16));
            var order = WGBioOrder.Quote(profile, proto);
            Assert.That(order, Is.Not.Null);
            Assert.That(order!.GooCost, Is.Zero);
            Assert.That(order.Reserve.EmptyTicks, Is.Zero);
            Assert.That(order.Reserve.Rate(proto), Is.EqualTo(15));
            var upgrade = WGBioOrder.Quote(draft, proto);
            Assert.That(upgrade!.GooCost, Is.EqualTo(150));
            Assert.That(upgrade.Reserve.Rate(proto), Is.EqualTo(40));
            Assert.That(profile.BioAugments, Is.EqualTo("Bio:0:8:0:0:WGSecondaryHeart=2"));
            var removal = WGBioOrder.Quote(profile.WithBioOrder(new() { ["WGSecondaryHeart"] = 0 }),
                proto);
            Assert.That(removal!.Reserve.Pack(), Is.Empty);
            Assert.That(removal.GooCost, Is.Zero);
            var arm = profile.WithAugments(new Dictionary<WGAugmentPlace, WGAugmentChoice>
            {
                [WGAugmentSlot.LeftArm] = new("WGAugmentCyberLeftArm", "WGAugmentStyleCyborg"),
            }).WithBioOrder(new() { ["WGRegenerativeMycelium"] = 1 });
            Assert.That(WGBioOrder.Quote(arm, proto), Is.Null);
            Assert.That(WGBioOrder.Quote(profile.WithTraitPreference("PrybarProsthetics", proto), proto), Is.Null);
            Assert.That(WGBioOrder.Quote(HumanoidCharacterProfile.DefaultWithSpecies("IPC")
                .WithBioOrder(new() { ["WGSecondaryHeart"] = 1 }), proto), Is.Null);
        });
        await pair.CleanReturnAsync();
    }
}

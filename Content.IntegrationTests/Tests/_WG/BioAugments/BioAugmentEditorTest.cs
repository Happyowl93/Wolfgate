using System.Collections.Generic;
using System.Linq;
using Content.Client._WG.Augments.UI;
using Content.Client._WG.BioAugments;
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
    public async Task RefillPreviewAndCompatibility()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var proto = client.ResolveDependency<IPrototypeManager>();
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBankBalance(30000)
                .WithBioAugments("Bio:0:8:0:0:WGSecondaryHeart=2", 300);
            Assert.That(profile.BankedGoo, Is.EqualTo(150));
            Assert.That(profile.WithBioAugments("", -1).BankedGoo, Is.Zero);
            var editor = new WGAugmentEditor();
            editor.SetProfile(profile);
            Assert.That(Children(editor).OfType<ProgressBar>().Single().Value, Is.Zero);
            Assert.That(Children(editor).OfType<WGAugmentRowButton>().Count(), Is.EqualTo(15));
            Children(editor).OfType<WGAugmentDoll>().Single().Selected = (WGAugmentPlace) WGAugmentSlot.RightArm;
            var draft = profile.WithBioOrder(new(), 150);
            editor.SetProfile(draft);
            Assert.That(Children(editor).OfType<ProgressBar>().Single().Value, Is.EqualTo(WGBioReserve.Capacity));
            Assert.That(Children(editor).OfType<WGAugmentIcon>().Count(), Is.EqualTo(15));
            var order = WGBioOrder.Quote(draft, proto);
            Assert.That(order, Is.Not.Null);
            Assert.That(order!.Doses, Is.EqualTo(150));
            Assert.That(order.Reserve.EmptyTicks, Is.Zero);
            Assert.That(order.Reserve.Rate(proto), Is.EqualTo(15));
            var upgrade = WGBioOrder.Quote(profile.WithBioOrder(new() { ["WGSecondaryHeart"] = 3 }, 0), proto);
            Assert.That(upgrade!.Doses, Is.EqualTo(profile.BankedGoo));
            Assert.That(upgrade.Reserve.Rate(proto), Is.EqualTo(40));
            Assert.That(profile.BioAugments, Is.EqualTo("Bio:0:8:0:0:WGSecondaryHeart=2"));
            Assert.That(WGBioOrder.Quote(profile.WithBioOrder(new(), 151), proto), Is.Null);
            Assert.That(WGBioOrder.Quote(profile.WithBioOrder(new(), -1), proto), Is.Null);
            var removal = WGBioOrder.Quote(profile.WithBioOrder(new() { ["WGSecondaryHeart"] = 0 }, 0),
                proto);
            Assert.That(removal!.Reserve.Pack(), Is.Empty);
            Assert.That(removal.Doses, Is.Zero);
            var arm = profile.WithAugments(new Dictionary<WGAugmentPlace, WGAugmentChoice>
            {
                [WGAugmentSlot.LeftArm] = new("WGAugmentCyberLeftArm", "WGAugmentStyleCyborg"),
            }).WithBioOrder(new() { ["WGRegenerativeMycelium"] = 1 }, 0);
            Assert.That(WGBioOrder.Quote(arm, proto), Is.Null);
            Assert.That(WGBioOrder.Quote(profile.WithTraitPreference("PrybarProsthetics", proto), proto), Is.Null);
            Assert.That(WGBioOrder.Quote(HumanoidCharacterProfile.DefaultWithSpecies("IPC")
                .WithBioOrder(new() { ["WGSecondaryHeart"] = 1 }, 0), proto), Is.Null);
        });
        await pair.CleanReturnAsync();
    }
}

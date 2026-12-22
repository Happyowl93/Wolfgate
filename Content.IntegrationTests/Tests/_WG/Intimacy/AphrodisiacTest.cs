using System.Collections.Generic;
using System.Linq;
using Content.Client._WG.DisplayOptions;
using Content.Client._WG.WolfChem.Narcotics;
using Content.IntegrationTests.Tests._WG.CombatConsole;
using Content.IntegrationTests.Tests._WG.Genitals;
using Content.Server._WG.Intimacy;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Profile;
using Content.Shared._WG.Intimacy;
using Content.Shared._WG.MeridianTraits.Hemophage;
using Content.Shared._WG.WolfChem.Narcotics;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Humanoid;
using Content.Shared.Verbs;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using static Content.IntegrationTests.Tests._WG.Genitals.GenitalTestHelpers;

namespace Content.IntegrationTests.Tests._WG.Intimacy;

/// <summary>Exercise the shaker, the private decision and revocation on a connected character.</summary>
[TestFixture]
public sealed class AphrodisiacTest
{
    private static IEnumerable<Control> Descendants(Control root) =>
        root.Children.SelectMany(child => new[] { child }.Concat(Descendants(child)));

    [TestCase("JuiceBerry", "JuiceCherry", "WGRoseglow")]
    [TestCase("JuicePineapple", "JuiceApple", "WGSunbright")]
    public async Task ShakerRecipe(string baseJuice, string secondJuice, string product)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var solutions = em.System<SharedSolutionContainerSystem>();
        await server.WaitAssertion(() =>
        {
            var shaker = em.SpawnAttachedTo("DrinkShaker", map.GridCoords);
            try
            {
                var mixer = em.GetComponent<ReactionMixerComponent>(shaker);
                Assert.That(solutions.TryGetSolution(shaker, "drink", out var batch, out var drink), Is.True);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, true);
                solutions.TryAddReagent(batch!.Value, baseJuice, 10);
                solutions.TryAddReagent(batch.Value, secondJuice, 5);
                solutions.TryAddReagent(batch.Value, "SodaWater", 5);
                solutions.UpdateChemicals(batch.Value, mixerComponent: mixer);
                Assert.That(drink!.GetTotalPrototypeQuantity(product).Int(), Is.Zero);
                server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, false);
                server.CfgMan.SetCVar(WolfgateCVars.AphrodisiacsEnabled, true);
                solutions.UpdateChemicals(batch.Value, mixerComponent: mixer);
                Assert.That(drink.GetTotalPrototypeQuantity(baseJuice).Int(), Is.EqualTo(10));
                server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, true);
                solutions.UpdateChemicals(batch.Value, mixerComponent: mixer);
                Assert.That(drink.GetTotalPrototypeQuantity(product).Int(), Is.EqualTo(20));
            }
            finally
            {
                server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, true);
                server.CfgMan.SetCVar(WolfgateCVars.AphrodisiacsEnabled, false);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, false);
                em.DeleteEntity(shaker);
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("decline")]
    [TestCase("rose")]
    [TestCase("sun")]
    [TestCase("stop")]
    [TestCase("withdraw")]
    [TestCase("disable")]
    public async Task DrinkChoice(string ending)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var system = em.System<InteractionDrinkSystem>();
        var player = await GenitalConsentTestHelpers.AttachToNewBody(pair);
        var uid = player.Body;
        var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
        bool Open() => ui.WindowRoot.Children.Any(c => c.Name == "AphrodisiacWindow");
        void Sip(bool forced = false)
        {
            var consumed = new Solution("WGRoseglow", 3);
            consumed.AddReagent("WGSunbright", 2);
            var drank = new WGDrankEvent(uid, consumed, forced);
            em.EventBus.RaiseLocalEvent(uid, ref drank);
        }

        async Task Click(string name)
        {
            await pair.RunTicksSync(4);
            await pair.Client.WaitAssertion(() =>
            {
                var window = ui.WindowRoot.Children.Single(c => c.Name == "AphrodisiacWindow");
                WGButtonTestInput.Click(Descendants(window).OfType<Button>().Single(b => b.Name == name));
            });
            await pair.RunTicksSync(5);
        }

        try
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, true);
                server.CfgMan.SetCVar(WolfgateCVars.AphrodisiacsEnabled, true);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPhysiology, true);
            });
            await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy");
            await server.WaitPost(() =>
            {
                SetMirror(em, uid, penis: new GenitalOrganState { Shape = PenisHuman, Step = 1, LengthCm = 15 });
                Sip();
            });
            await pair.RunTicksSync(5);
            Assert.That(Open(), Is.False);
            await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy", "WGAphrodisiacs");
            await server.WaitPost(() =>
            {
                Sip(true);
                var appearance = em.GetComponent<HumanoidAppearanceComponent>(uid);
                appearance.Age = 17;
                Sip();
                appearance.Age = 30;
            });
            await pair.RunTicksSync(5);
            Assert.That(Open(), Is.False);
            await server.WaitPost(() => Sip());
            await GenitalConsentTestHelpers.WaitFor(pair, Open, "private drink offer");
            await server.WaitAssertion(() =>
            {
                Assert.That(system.Sensitivity(uid), Is.EqualTo(100));
                Assert.That(em.GetComponent<GenitalsComponent>(uid).Arousal, Is.Zero);
            });
            if (ending == "decline")
            {
                await Click("DeclineDrink");
                await server.WaitPost(() => Sip());
                await pair.RunTicksSync(5);
                Assert.That(Open(), Is.False);
            }
            else if (ending == "rose")
            {
                await Click("AcceptRoseglow");
                await server.WaitPost(() => Sip());
                await pair.RunTicksSync(340);
                await server.WaitAssertion(() => Assert.That(em.GetComponent<GenitalsComponent>(uid).Arousal, Is.EqualTo(4)));
                await pair.Client.WaitAssertion(() =>
                {
                    var rose = pair.Client.EntMan.System<WGWorldEffectsSystem>().Sample();
                    Assert.That(rose.Midtones.X, Is.GreaterThan(rose.Midtones.Y));
                    Assert.That(rose.Edge.Z, Is.Positive);
                    Assert.That(rose.Highlights.X, Is.Zero);
                });
                await Click("DeclineDrink");
            }
            else
            {
                await Click("AcceptSunbright");
                await server.WaitAssertion(() =>
                {
                    Assert.That(system.Sensitivity(uid), Is.EqualTo(150));
                    var body = em.GetComponent<GenitalsComponent>(uid);
                    body.SourceProfile = GenitalProfile.Empty.WithPhysiology(new InteractionPhysiology { Sensitivity = 180 });
                    Assert.That(system.Sensitivity(uid), Is.EqualTo(200));
                    body.SourceProfile = GenitalProfile.Empty.WithPhysiology(new InteractionPhysiology { Sensitivity = 0 });
                    Assert.That(system.Sensitivity(uid), Is.Zero);
                    body.SourceProfile = GenitalProfile.Empty;
                    Sip();
                });
                if (ending == "sun")
                {
                    var sessions = em.System<IntimacySystem>();
                    var panel = pair.Client.EntMan.System<Content.Client._WG.Intimacy.IntimacySystem>();
                    await server.WaitPost(() =>
                    {
                        var verbs = em.System<SharedVerbSystem>();
                        var text = server.ResolveDependency<ILocalizationManager>().GetString("wg-intimacy-self");
                        verbs.ExecuteVerb(verbs.GetLocalVerbs(uid, uid, typeof(InteractionVerb))
                            .Single(v => v.Text == text), uid, uid);
                    });
                    await GenitalConsentTestHelpers.WaitFor(pair, () => panel.IsOpen, "private panel");
                    await server.WaitPost(() => sessions.Handle(player.Session, new IntimacyRequest(panel.Revision,
                        IntimacyCommand.Propose, "WGManualShaft", intensity: InteractionIntensity.Strong)));
                    await pair.RunTicksSync(server.Timing.TickRate / 2);
                    await GenitalConsentTestHelpers.WaitFor(pair,
                        () => em.GetComponent<GenitalsComponent>(uid).Arousal > 0, "Sunbright contact");
                    await server.WaitAssertion(() =>
                    {
                        Assert.That(em.GetComponent<GenitalsComponent>(uid).Arousal, Is.EqualTo(6));
                        Assert.That(sessions.Pleasure(uid)!.Value, Is.EqualTo(4));
                        sessions.Pleasure(uid)!.Adjust(9300);
                        var drugs = em.EnsureComponent<WGIntoxicationComponent>(uid);
                        drugs.Levels["WGChorus"] = drugs.Fed["WGChorus"] = 7f;
                        drugs.Levels["WGOpium"] = drugs.Fed["WGOpium"] = 3f;
                        drugs.Levels["WGBarAlcohol"] = drugs.Fed["WGBarAlcohol"] = 3f;
                        em.Dirty(uid, drugs);
                    });
                    await pair.RunTicksSync(server.Timing.TickRate * 2);
                    await pair.Client.WaitAssertion(() =>
                    {
                        var client = pair.Client;
                        var world = client.EntMan.System<WGWorldEffectsSystem>();
                        var drugs = client.ResolveDependency<IOverlayManager>().GetOverlay<WGIntoxicationOverlay>();
                        client.EntMan.System<WGIntoxicationSystem>().FrameUpdate(1f);
                        panel.FrameUpdate(1f);
                        var mix = world.Sample();
                        Assert.That(drugs.Intensity(WGDrugFamily.Psychedelic), Is.Positive);
                        Assert.That(drugs.Intensity(WGDrugFamily.Alcohol), Is.Positive);
                        Assert.That(drugs.Intensity(WGDrugFamily.Opioid), Is.Positive);
                        Assert.That(drugs.Intensity(WGDrugFamily.Empathogen), Is.Zero);
                        Assert.That(drugs.Persistence, Is.InRange(0.1f, 0.93f));
                        Assert.That(mix.Focus, Is.InRange(0.9f, 1f));
                        Assert.That(mix.Highlights.X, Is.GreaterThan(mix.Highlights.Z));
                        Assert.That(mix.Edge.X, Is.Positive);
                        try
                        {
                            client.CfgMan.SetCVar(InteractionPreferences.ScreenEffects, false);
                            var publicOnly = world.Sample();
                            Assert.That(publicOnly.Highlights.X, Is.Zero);
                            Assert.That(publicOnly.Edge.X, Is.Zero);
                            Assert.That(publicOnly.Focus, Is.InRange(0.01f, 0.5f));
                            client.CfgMan.SetCVar(Content.Shared.CCVar.CCVars.ReducedMotion, true);
                            Assert.That(drugs.Persistence, Is.Zero);
                        }
                        finally
                        {
                            client.CfgMan.SetCVar(InteractionPreferences.ScreenEffects, true);
                            client.CfgMan.SetCVar(Content.Shared.CCVar.CCVars.ReducedMotion, false);
                        }
                    });
                }
                if (ending == "withdraw")
                    await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy");
                else if (ending == "disable")
                    await server.WaitPost(() => server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, false));
                else
                    await Click("DeclineDrink");
            }

            await GenitalConsentTestHelpers.WaitFor(pair, () => !Open(), "private drink dismissal");
            await pair.Client.WaitAssertion(() =>
            {
                var mix = pair.Client.EntMan.System<WGWorldEffectsSystem>().Sample();
                Assert.That(mix.Highlights.X, Is.Zero);
                Assert.That(mix.Midtones.X, Is.Zero);
            });
            await server.WaitAssertion(() => Assert.That(system.Sensitivity(uid), Is.EqualTo(100)));
        }
        finally
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.AphrodisiacsEnabled, false);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, false);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPhysiology, false);
                server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, true);
            });
        }
        await pair.CleanReturnAsync();
    }
}

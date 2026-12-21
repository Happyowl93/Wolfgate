using System.Linq;
using Content.IntegrationTests.Tests._WG.Genitals;
using Content.Server._WG.Genitals;
using Content.Server._WG.Intimacy;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Content.Shared._WG.Genitals.Profile;
using Content.Shared._WG.Intimacy;
using Content.Shared.Humanoid;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using static Content.IntegrationTests.Tests._WG.Genitals.GenitalTestHelpers;
using ClientPanel = Content.Client._WG.Intimacy.IntimacySystem;

namespace Content.IntegrationTests.Tests._WG.Intimacy;

/// <summary>Exercise live server switches, strict consent, reproductive eligibility and the private panel.</summary>
[TestFixture]
public sealed class IntimacyTest
{
    [Test]
    public async Task SwitchesAndConsent()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var cfg = server.CfgMan;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var sessions = em.System<IntimacySystem>();
        var reproduction = em.System<ReproductionSystem>();
        var anatomy = em.System<GenitalsSystem>();
        var consent = em.System<GenitalConsentSystem>();

        await server.WaitAssertion(() =>
        {
            var a = GenitalConsentTestHelpers.SpawnPresentAdult(em, map.GridCoords);
            var b = GenitalConsentTestHelpers.SpawnPresentAdult(em, map.GridCoords);
            try
            {
                GrantConsent(em, a, "WGIntimacy", "WGReproduction");
                GrantConsent(em, b);
                Assert.That(sessions.Eligible(a), Is.False);
                cfg.SetCVar(WolfgateCVars.IntimacyEnabled, true);
                Assert.That(sessions.Eligible(a), Is.True);
                Assert.That(sessions.Eligible(b), Is.False);
                GrantConsent(em, b, "WGIntimacy");
                GenitalConsentTestHelpers.SetSsd(em, b, true);
                Assert.That(sessions.Eligible(b), Is.False);
                GenitalConsentTestHelpers.SetSsd(em, b, false);
                var appearance = em.GetComponent<HumanoidAppearanceComponent>(b);
                appearance.Age = 17;
                Assert.That(sessions.Eligible(b), Is.False);
                appearance.Age = 30;
                Assert.That(sessions.Eligible(b), Is.True);

                var donor = SetMirror(em, a, penis: new GenitalOrganState { Shape = PenisHuman }, testicles: new GenitalOrganState());
                SetMirror(em, b, vagina: new GenitalOrganState { Shape = VaginaHuman }, womb: true);
                cfg.SetCVar(WolfgateCVars.ReproductionEnabled, true);
                Assert.That(reproduction.CanConceive(a, b), Is.False);
                cfg.SetCVar(WolfgateCVars.ClimaxEnabled, true);
                Assert.That(reproduction.CanConceive(a, b), Is.False);
                GrantConsent(em, b, "WGIntimacy", "WGReproduction");
                var recipient = SetMirror(em, b, vagina: new GenitalOrganState { Shape = VaginaHuman }, womb: true);
                Assert.That(reproduction.CanConceive(a, b), Is.False, "Existing characters are not opted in.");
                donor.SourceProfile = GenitalProfile.Empty.WithFertility(true, 100, ConceptionRoute.None);
                recipient.SourceProfile = GenitalProfile.Empty.WithFertility(true, 0, ConceptionRoute.All);
                Assert.That(reproduction.CanConceive(a, b), Is.False);
                recipient.SourceProfile = GenitalProfile.Empty.WithFertility(true, 45, ConceptionRoute.All);
                Assert.That(reproduction.AvailableRoutes(a, b), Is.EqualTo(ConceptionRoute.All));
                Assert.That(reproduction.AllowsRoute(a, b, ConceptionRoute.All), Is.False);
                Assert.That(reproduction.AllowsRoute(a, b, ConceptionRoute.None), Is.False);
                recipient.SourceProfile = recipient.SourceProfile.WithFertility(true, 45, ConceptionRoute.Anal);
                Assert.That(reproduction.AllowsRoute(a, b, ConceptionRoute.Anal), Is.True);
                Assert.That(reproduction.AllowsRoute(a, b, ConceptionRoute.Oral), Is.False);
                Assert.That(reproduction.AllowsRoute(a, b, ConceptionRoute.Vaginal), Is.False);
                recipient.SourceProfile = recipient.SourceProfile.WithFertility(true, 45, ConceptionRoute.All);
                Assert.That(reproduction.CanConceive(a, b), Is.True);
                recipient.Lost = GenitalSlotFlags.Womb;
                Assert.That(reproduction.CanConceive(a, b), Is.False);
                recipient.Lost = GenitalSlotFlags.None;

                cfg.SetCVar(WolfgateCVars.NsfwEnabled, false);
                Assert.That(anatomy.AnatomyEnabled, Is.False);
                Assert.That(anatomy.CanReceiveAnatomy(null, b), Is.False);
                Assert.That(consent.CanExamine(a, b), Is.False);
                Assert.That(sessions.Eligible(a), Is.False);
                Assert.That(reproduction.CanConceive(a, b), Is.False);
                Assert.That(recipient.Womb, Is.False);
                cfg.SetCVar(WolfgateCVars.AnatomyEnabled, false);
                cfg.SetCVar(WolfgateCVars.NsfwEnabled, true);
                Assert.That(anatomy.AnatomyEnabled, Is.False);
            }
            finally
            {
                cfg.SetCVar(WolfgateCVars.ReproductionEnabled, false);
                cfg.SetCVar(WolfgateCVars.ClimaxEnabled, false);
                cfg.SetCVar(WolfgateCVars.IntimacyEnabled, false);
                cfg.SetCVar(WolfgateCVars.NsfwEnabled, true);
                cfg.SetCVar(WolfgateCVars.AnatomyEnabled, true);
                em.DeleteEntity(a);
                em.DeleteEntity(b);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MasterClosesOpenPanel()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var player = await GenitalConsentTestHelpers.AttachToNewBody(pair);
        var panel = pair.Client.EntMan.System<ClientPanel>();
        var verbs = server.EntMan.System<SharedVerbSystem>();
        var loc = server.ResolveDependency<ILocalizationManager>();
        try
        {
            await server.WaitPost(() => server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, true));
            await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy");
            await server.WaitAssertion(() =>
            {
                var body = SetMirror(server.EntMan, player.Body,
                    penis: new GenitalOrganState { Shape = PenisHuman, Step = 1, LengthCm = 15 });
                Assert.That(server.EntMan.System<SharedArousalSystem>().SetArousal((player.Body, body), 100), Is.True);
                var verb = verbs.GetLocalVerbs(player.Body, player.Body, typeof(InteractionVerb))
                    .Single(v => v.Text == loc.GetString("wg-intimacy-self"));
                verbs.ExecuteVerb(verb, player.Body, player.Body);
            });
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.IsOpen, "private panel");
            var initial = panel.Revision;
            await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(
                new IntimacyRequest(initial, IntimacyCommand.Propose, "WGIntimateContact")));
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > initial, "the solo interaction");
            var active = panel.Revision;
            await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(
                new IntimacyRequest(active, IntimacyCommand.Climax)));
            await pair.RunTicksSync(5);
            await server.WaitAssertion(() => Assert.That(server.EntMan.GetComponent<GenitalsComponent>(player.Body).Arousal,
                Is.EqualTo(100), "Disabled climax must ignore a direct request."));
            await server.WaitPost(() => server.CfgMan.SetCVar(WolfgateCVars.ClimaxEnabled, true));
            await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(
                new IntimacyRequest(initial, IntimacyCommand.Climax)));
            await pair.RunTicksSync(5);
            Assert.That(panel.Revision, Is.EqualTo(active), "The old request must not finish the new action.");
            await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(
                new IntimacyRequest(active, IntimacyCommand.Climax)));
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > active, "climax");
            await server.WaitAssertion(() => Assert.That(server.EntMan.GetComponent<GenitalsComponent>(player.Body).Arousal,
                Is.Zero));
            await server.WaitPost(() => server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, false));
            await GenitalConsentTestHelpers.WaitFor(pair, () => !panel.IsOpen, "master switch to close panel");
        }
        finally
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.ClimaxEnabled, false);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, false);
                server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, true);
            });
        }
        await pair.CleanReturnAsync();
    }
}

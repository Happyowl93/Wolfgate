using System.Collections.Generic;
using System.Linq;
using Content.Client._WG.Genitals;
using Content.Client._WG.Genitals.UI;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.IntegrationTests.Tests._WG.CombatConsole;
using Content.IntegrationTests.Tests._WG.Genitals;
using Content.Server._WG.Intimacy;
using Content.Server.Nutrition.Components;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Profile;
using Content.Shared._WG.Intimacy;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Movement.Components;
using Content.Shared.Nutrition.Components;
using Robust.Client.GameObjects;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;
using static Content.IntegrationTests.Tests._WG.Genitals.GenitalTestHelpers;

namespace Content.IntegrationTests.Tests._WG.Intimacy;

/// <summary>Live creator controls, owner-only stage display, shared overlays and effects cleanup.</summary>
[TestFixture]
public sealed class PregnancyTest
{
    private static IEnumerable<Control> Children(Control parent) =>
        parent.Children.SelectMany(child => new[] { child }.Concat(Children(child)));

    [Test]
    public async Task CreatorTab()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true });
        var server = pair.Server;
        var client = pair.Client;
        var states = client.ResolveDependency<IStateManager>();
        await pair.RunTicksSync(1);
        await PoolManager.WaitUntil(client, () => states.CurrentState is LobbyState, 600);
        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, true);
            server.CfgMan.SetCVar(WolfgateCVars.ClimaxEnabled, true);
            server.CfgMan.SetCVar(WolfgateCVars.ReproductionEnabled, true);
            server.CfgMan.SetCVar(WolfgateCVars.KnottingEnabled, true);
            server.CfgMan.SetCVar(WolfgateCVars.OvipositionEnabled, true);
            server.CfgMan.SetCVar(WolfgateCVars.IntimacyFluids, true);
            server.CfgMan.SetCVar(WolfgateCVars.IntimacyPhysiology, true);
        });
        await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle);
        HumanoidProfileEditor profile = default!;
        WolfgateGenitalEditor editor = default!;
        await client.WaitPost(() =>
        {
            var lobby = ((LobbyState) states.CurrentState).Lobby!;
            lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup);
            profile = Children(lobby).OfType<HumanoidProfileEditor>().Single();
            editor = profile.FindControl<WolfgateGenitalEditor>("GenitalEditor");
            editor.SetProfile(GenitalProfile.Empty.WithVagina(new VaginaProfile(VaginaHuman)));
        });
        await pair.RunTicksSync(5);
        await client.WaitAssertion(() =>
        {
            var button = Children(profile).OfType<Button>().Single(b => b.Name == "NsfwTabButton");
            Assert.That(button.Text, Is.EqualTo("NSFW"));
            WGButtonTestInput.Click(button);
        });
        await pair.RunTicksSync(4);
        await client.WaitAssertion(() => WGButtonTestInput.Toggle(editor.FindControl<CheckBox>("FertileCheck"), true));
        await pair.RunTicksSync(3);
        await client.WaitAssertion(() =>
        {
            editor.FindControl<Slider>("ChanceSlider").Value = 37;
            WGButtonTestInput.Toggle(editor.FindControl<CheckBox>("AnalRoute"), true);
            WGButtonTestInput.Toggle(editor.FindControl<CheckBox>("OralRoute"), true);
            WGButtonTestInput.Toggle(editor.FindControl<CheckBox>("CanKnotCheck"), true);
            WGButtonTestInput.Toggle(editor.FindControl<CheckBox>("CanBeKnottedCheck"), true);
            WGButtonTestInput.Toggle(editor.FindControl<CheckBox>("LayEggsCheck"), true);
            var choice = editor.FindControl<OptionButton>("FluidChoice");
            Assert.That(choice.VisibleInTree, Is.True);
            Assert.That(choice.ItemCount, Is.EqualTo(1));
            Assert.That(choice.SelectedId, Is.EqualTo((int) EjaculateType.Cum));
            var slider = Children(editor).OfType<Slider>().Single(c => c.Name == "sensitivity");
            Assert.That(slider.VisibleInTree, Is.True);
            Assert.That(slider.Value, Is.EqualTo(100));
            slider.Value = 75;
            var anatomy = profile.Profile!.Genitals;
            Assert.That(anatomy.Physiology.Sensitivity, Is.EqualTo(75));
            Assert.That(anatomy.CanKnot && anatomy.CanBeKnotted, Is.True);
            Assert.That(anatomy.LayEggs, Is.True);
            Assert.That(anatomy.Fertile, Is.True);
            Assert.That(anatomy.PregnancyChance, Is.EqualTo(37));
            Assert.That(anatomy.Routes, Is.EqualTo(ConceptionRoute.Anal | ConceptionRoute.Oral));
        });
        await server.WaitPost(() => server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, false));
        await pair.RunTicksSync(5);
        await client.WaitAssertion(() =>
        {
            Assert.That(editor.VisibleInTree, Is.False);
            Assert.That(Children(profile).Any(c => c.Name == "NsfwTabButton"), Is.False);
        });
        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, true);
            server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, false);
            server.CfgMan.SetCVar(WolfgateCVars.ClimaxEnabled, false);
            server.CfgMan.SetCVar(WolfgateCVars.ReproductionEnabled, false);
            server.CfgMan.SetCVar(WolfgateCVars.KnottingEnabled, false);
            server.CfgMan.SetCVar(WolfgateCVars.OvipositionEnabled, false);
            server.CfgMan.SetCVar(WolfgateCVars.IntimacyFluids, false);
            server.CfgMan.SetCVar(WolfgateCVars.IntimacyPhysiology, false);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OvipositionLifecycle()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var cfg = server.CfgMan;
        var em = server.EntMan;
        var player = await GenitalConsentTestHelpers.AttachToNewBody(pair);
        var body = player.Body;
        var system = em.System<ReproductionSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        var source = EntityUid.Invalid;

        List<EntityUid> Eggs()
        {
            var eggs = new List<EntityUid>();
            var query = em.EntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var meta, out var transform))
            {
                if (meta.EntityPrototype?.ID == "WGInertEgg" && transform.MapID == player.Map.MapId)
                    eggs.Add(uid);
            }
            return eggs;
        }

        await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy", "WGReproduction");
        try
        {
            await server.WaitAssertion(() =>
            {
                cfg.SetCVar(WolfgateCVars.IntimacyEnabled, true);
                cfg.SetCVar(WolfgateCVars.ClimaxEnabled, true);
                cfg.SetCVar(WolfgateCVars.ReproductionEnabled, true);
                source = GenitalConsentTestHelpers.SpawnPresentAdult(em, player.Map.GridCoords);
                GrantConsent(em, source, "WGIntimacy", "WGReproduction");
                var donor = SetMirror(em, source, penis: new GenitalOrganState { Shape = PenisHuman }, testicles: new GenitalOrganState());
                donor.SourceProfile = GenitalProfile.Empty.WithFertility(true, 100, ConceptionRoute.None);
                var recipient = SetMirror(em, body, vagina: new GenitalOrganState { Shape = VaginaHuman }, womb: true);
                recipient.SourceProfile = GenitalProfile.Empty.WithFertility(true, 100, ConceptionRoute.Vaginal).WithOviposition(true);
                Assert.That(system.CanConceive(source, body), Is.False, "No silent fallback to regular pregnancy.");
                cfg.SetCVar(WolfgateCVars.OvipositionEnabled, true);
                Assert.That(system.Conceive(source, body, ConceptionRoute.Anal), Is.False);
                Assert.That(system.Conceive(source, body, ConceptionRoute.Vaginal), Is.True);
                Assert.That(system.Conceive(source, body, ConceptionRoute.Vaginal), Is.False);
                var clutch = em.GetComponent<PrivatePregnancyComponent>(body);
                Assert.That(clutch.Remaining, Is.EqualTo(3));
                Assert.That(clutch.NextEgg - clutch.Started, Is.EqualTo(TimeSpan.FromMinutes(5)));
                Assert.That(Eggs(), Is.Empty);
                cfg.SetCVar(WolfgateCVars.EggCount, 1);
                clutch.Started = timing.CurTime - TimeSpan.FromMinutes(5);
                clutch.NextEgg = timing.CurTime;
            });

            for (var laid = 1; laid <= 3; laid++)
            {
                await pair.RunTicksSync(65);
                await server.WaitAssertion(() =>
                {
                    Assert.That(Eggs(), Has.Count.EqualTo(laid));
                    if (laid == 3)
                        return;

                    var clutch = em.GetComponent<PrivatePregnancyComponent>(body);
                    var view = new IntimacyView();
                    system.Describe(body, view);
                    Assert.That(view.EggsRemaining, Is.EqualTo(3 - laid));
                    Assert.That(view.NextEggSeconds, Is.InRange(55, 60));
                    clutch.NextEgg = timing.CurTime;
                });
            }

            await server.WaitAssertion(() =>
            {
                Assert.That(system.Stage(body), Is.Zero);
                Assert.That(em.HasComponent<PregnancyStageComponent>(body), Is.False);
                var egg = Eggs().First();
                Assert.That(em.HasComponent<FoodComponent>(egg), Is.False);
                Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(body, egg), Is.True);
                Assert.That(system.Conceive(source, body, ConceptionRoute.Vaginal), Is.True);
                Assert.That(system.Clear(body), Is.True);
                Assert.That(system.Conceive(source, body, ConceptionRoute.Vaginal), Is.True);
                cfg.SetCVar(WolfgateCVars.OvipositionEnabled, false);
                Assert.That(em.HasComponent<PrivatePregnancyComponent>(body), Is.False);
                Assert.That(Eggs(), Has.Count.EqualTo(3));
            });
        }
        finally
        {
            await server.WaitPost(() =>
            {
                cfg.SetCVar(WolfgateCVars.EggCount, 3);
                cfg.SetCVar(WolfgateCVars.OvipositionEnabled, false);
                cfg.SetCVar(WolfgateCVars.ReproductionEnabled, false);
                cfg.SetCVar(WolfgateCVars.ClimaxEnabled, false);
                cfg.SetCVar(WolfgateCVars.IntimacyEnabled, false);
            });
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PregnancyLifecycle()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var player = await GenitalConsentTestHelpers.AttachToNewBody(pair);
        var body = player.Body;
        var system = em.System<ReproductionSystem>();
        var timing = server.ResolveDependency<IGameTiming>();
        await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy", "WGReproduction");
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, true);
            server.CfgMan.SetCVar(WolfgateCVars.ClimaxEnabled, true);
            server.CfgMan.SetCVar(WolfgateCVars.ReproductionEnabled, true);
            var source = GenitalConsentTestHelpers.SpawnPresentAdult(em, player.Map.GridCoords);
            GrantConsent(em, source, "WGIntimacy", "WGReproduction");
            var donor = SetMirror(em, source, penis: new GenitalOrganState { Shape = PenisHuman }, testicles: new GenitalOrganState());
            donor.SourceProfile = GenitalProfile.Empty.WithFertility(true, 100, ConceptionRoute.None);
            var recipient = SetMirror(em, body, vagina: new GenitalOrganState { Shape = VaginaHuman }, womb: true);
            recipient.SourceProfile = GenitalProfile.Empty.WithFertility(true, 100, ConceptionRoute.Vaginal);
            Assert.That(system.Conceive(source, body, ConceptionRoute.Anal), Is.False);
            Assert.That(system.Conceive(source, body, ConceptionRoute.Vaginal), Is.True);
            Assert.That(system.Conceive(source, body, ConceptionRoute.Vaginal), Is.False);
            Assert.That(system.Stage(body), Is.EqualTo(1));
            Assert.That(recipient.VisiblePregnancyStage, Is.Zero);
            em.GetComponent<PrivatePregnancyComponent>(body).Started = timing.CurTime - TimeSpan.FromMinutes(46);
            em.DeleteEntity(source);
        });
        await pair.RunTicksSync(65);
        var clientBody = pair.ToClientUid(body);
        var visuals = pair.Client.EntMan.System<GenitalsVisualizerSystem>();
        var sprites = pair.Client.EntMan.System<SpriteSystem>();
        bool Drawn()
        {
            var sprite = pair.Client.EntMan.GetComponent<SpriteComponent>(clientBody);
            return sprites.TryGetLayer((clientBody, sprite), "Pregnant-4-belly_pregnant-4", out var layer, false)
                && layer.Visible;
        }

        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(visuals.PregnancyOverlay(clientBody)?.ID, Is.EqualTo("Pregnant-4"));
            Assert.That(Drawn(), Is.True);
        });
        await server.WaitAssertion(() =>
        {
            var stage = em.GetComponent<PregnancyStageComponent>(body);
            Assert.That(stage.Speed, Is.EqualTo(0.94f).Within(0.001f));
            var movement = em.GetComponent<MovementSpeedModifierComponent>(body);
            var hunger = em.GetComponent<HungerComponent>(body);
            var before = movement.CurrentSprintSpeed;
            var drain = hunger.ActualDecayRate;
            server.CfgMan.SetCVar(WolfgateCVars.PregnancyEffects, false);
            Assert.That(stage.Speed, Is.EqualTo(1f));
            Assert.That(before, Is.EqualTo(movement.CurrentSprintSpeed * 0.94f).Within(0.001f));
            Assert.That(drain, Is.EqualTo(hunger.ActualDecayRate * 1.3f).Within(0.001f));
            server.CfgMan.SetCVar(WolfgateCVars.PregnancyVisuals, false);
        });
        await pair.RunTicksSync(5);
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(visuals.PregnancyOverlay(clientBody), Is.Null);
            Assert.That(Drawn(), Is.False);
        });
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, false);
            Assert.That(em.HasComponent<PregnancyStageComponent>(body), Is.False);
            Assert.That(em.HasComponent<PrivatePregnancyComponent>(body), Is.False);
            server.CfgMan.SetCVar(WolfgateCVars.ReproductionEnabled, false);
            server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, false);
            server.CfgMan.SetCVar(WolfgateCVars.ClimaxEnabled, false);
            server.CfgMan.SetCVar(WolfgateCVars.PregnancyEffects, true);
            server.CfgMan.SetCVar(WolfgateCVars.PregnancyVisuals, true);
            server.CfgMan.SetCVar(WolfgateCVars.NsfwEnabled, true);
        });
        await pair.CleanReturnAsync();
    }
}

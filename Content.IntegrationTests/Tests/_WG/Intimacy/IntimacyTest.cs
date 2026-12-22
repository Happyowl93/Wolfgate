using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Tests._WG.CombatConsole;
using Content.IntegrationTests.Tests._WG.Genitals;
using Content.Server._WG.Genitals;
using Content.Server._WG.Intimacy;
using Content.Server.Fluids.EntitySystems;
using Content.Server.Gravity;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.CharacterSize;
using Content.Shared._WG.CCVar;
using Content.Shared._WG.Genitals;
using Content.Shared._WG.Genitals.Components;
using Content.Shared._WG.Genitals.Systems;
using Content.Shared._WG.Genitals.Profile;
using Content.Shared._WG.Intimacy;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Buckle.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.CombatMode;
using Content.Shared.Standing;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Gravity;
using Content.Shared.Humanoid;
using Content.Shared.Maps;
using Content.Shared.Verbs;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Map;
using static Content.IntegrationTests.Tests._WG.Genitals.GenitalTestHelpers;
using ClientPanel = Content.Client._WG.Intimacy.IntimacySystem;

namespace Content.IntegrationTests.Tests._WG.Intimacy;

/// <summary>Exercise live server switches, strict consent, reproductive eligibility and the private panel.</summary>
[TestFixture]
public sealed class IntimacyTest
{
    private static IEnumerable<Control> Descendants(Control root) =>
        root.Children.SelectMany(child => new[] { child }.Concat(Descendants(child)));

    internal static T Find<T>(IUserInterfaceManager ui, string name) where T : Control =>
        Descendants(ui.WindowRoot.Children.Single(c => c.Name == "PrivateInteraction"))
            .OfType<T>().Single(c => c.Name == name);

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

    [TestCase("hit")]
    [TestCase("combat")]
    [TestCase("external")]
    [TestCase("face")]
    [TestCase("tune")]
    [TestCase("friendly")]
    [TestCase("roles")]
    [TestCase("continuity")]
    [TestCase("skip")]
    [TestCase("withdraw")]
    [TestCase("no-fluid")]
    [TestCase("release")]
    [TestCase("oral")]
    [TestCase("anal")]
    [TestCase("timeout")]
    [TestCase("disable")]
    [TestCase("stale-stop")]
    [TestCase("block")]
    [TestCase("pregnancy")]
    [TestCase("auto")]
    [TestCase("auto-reverse")]
    [TestCase("auto-pause")]
    [TestCase("auto-opt-out")]
    [TestCase("auto-route")]
    [TestCase("auto-manual")]
    [TestCase("auto-both")]
    [TestCase("auto-preset")]
    [TestCase("auto-hold")]
    [TestCase("auto-together")]
    [TestCase("duration")]
    [TestCase("partner-key")]
    [TestCase("nearby-chat")]
    [TestCase("holds")]
    [TestCase("lap-hold")]
    [TestCase("wall-hold")]
    [TestCase("cradle-hold")]
    [TestCase("back-hold")]
    [TestCase("nestle-hold")]
    [TestCase("opt-out")]
    public async Task InternalContact(string ending)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var cfg = server.CfgMan;
        var sessions = em.System<IntimacySystem>();
        var fluids = em.System<IntimacyFluidSystem>();
        var verbs = em.System<SharedVerbSystem>();
        var loc = server.ResolveDependency<ILocalizationManager>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var panel = pair.Client.EntMan.System<ClientPanel>();
        var player = await GenitalConsentTestHelpers.AttachToNewBody(pair);
        var target = player.Body;
        var dummy = await server.AddDummySession();
        EntityUid source = default;

        var automatic = ending is "auto" or "auto-reverse" or "auto-pause" or "auto-opt-out"
            or "auto-route" or "auto-manual" or "auto-both" or "auto-preset" or "auto-hold" or "auto-together";
        var holds = ending is "holds" or "lap-hold" or "wall-hold" or "cradle-hold" or "back-hold" or "nestle-hold";
        bool Joined() => em.TryGetComponent<JointComponent>(source, out var joints)
            && joints.GetJoints.Values.Any(joint => joint.BodyBUid == target || joint.BodyAUid == target);

        async Task Command(bool bySource, IntimacyCommand command, string action = null,
            ConceptionRoute route = ConceptionRoute.None)
        {
            var revision = panel.Revision;
            var request = new IntimacyRequest(revision, command, action, route);
            if (bySource)
                await server.WaitPost(() => sessions.Handle(dummy, request));
            else
                await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(request));
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > revision, command.ToString());
        }

        try
        {
            await server.WaitPost(() =>
            {
                cfg.SetCVar(WolfgateCVars.IntimacyEnabled, true);
                cfg.SetCVar(WolfgateCVars.ClimaxEnabled, true);
                cfg.SetCVar(WolfgateCVars.KnottingEnabled, true);
                cfg.SetCVar(WolfgateCVars.KnottingSeconds, ending == "timeout" ? 1 : 30);
                cfg.SetCVar(WolfgateCVars.IntimacyPositions, holds || ending is "combat" or "continuity" or "timeout" or "opt-out");
                cfg.SetCVar(WolfgateCVars.IntimacyContinuity, automatic || holds || ending is "continuity" or "external");
                cfg.SetCVar(WolfgateCVars.IntimacyPairing, holds || ending is "continuity" or "timeout" or "opt-out");
                cfg.SetCVar(WolfgateCVars.IntimacyReactions, ending == "continuity");
                cfg.SetCVar(WolfgateCVars.IntimacyPhysiology, ending == "combat");
                cfg.SetCVar(WolfgateCVars.IntimacyEquipment, ending == "partner-key");
                cfg.SetCVar(WolfgateCVars.ReproductionEnabled, automatic || ending == "pregnancy");
                if (automatic)
                    cfg.SetCVar(WolfgateCVars.AutomaticClimaxSeconds, 2);
                cfg.SetCVar(WolfgateCVars.IntimacyFluids, true);
                source = GenitalConsentTestHelpers.SpawnPresentAdult(em, player.Map.GridCoords);
                server.PlayerMan.SetAttachedEntity(dummy, source);
            });
            if (automatic)
                await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy", "WGIntimacyFluids", "WGReproduction");
            else if (holds)
                await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy", "WGIntimacyFluids",
                    "WGIntimacyStrongHolds");
            else if (ending == "pregnancy")
                await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy", "WGReproduction");
            else
                await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy", "WGIntimacyFluids", "WGIntimacyGear");
            await server.WaitAssertion(() =>
            {
                if (automatic)
                    GrantConsent(em, source, "WGIntimacy", "WGIntimacyFluids", "WGReproduction");
                else if (ending == "pregnancy")
                    GrantConsent(em, source, "WGIntimacy", "WGReproduction");
                else if (ending == "no-fluid")
                    GrantConsent(em, source, "WGIntimacy");
                else
                    GrantConsent(em, source, "WGIntimacy", "WGIntimacyFluids", "WGIntimacyGear");
                GenitalConsentTestHelpers.SetSsd(em, source, false);
                if (ending == "oral")
                {
                    Assert.That(sessions.NearbyViewer(source, target, target), Is.False);
                    GrantConsent(em, source, "WGIntimacy", "WGIntimacyFluids", "WGIntimacyNearby");
                    Assert.That(sessions.NearbyViewer(source, target, target), Is.True);
                }
                var a = SetMirror(em, source, penis: new GenitalOrganState { Shape = PenisHuman, Step = 1, LengthCm = 15 },
                    testicles: new GenitalOrganState());
                var b = SetMirror(em, target, vagina: new GenitalOrganState { Shape = VaginaHuman, Step = 1 },
                    womb: automatic || ending == "pregnancy");
                a.SourceProfile = GenitalProfile.Empty.WithKnotting(true, false);
                b.SourceProfile = GenitalProfile.Empty.WithKnotting(false, ending != "opt-out");
                if (automatic || ending == "pregnancy")
                {
                    a.SourceProfile = GenitalProfile.Empty.WithFertility(true, 100, ConceptionRoute.None);
                    b.SourceProfile = GenitalProfile.Empty.WithFertility(true, 100,
                        ending == "auto-route" ? ConceptionRoute.Oral : ConceptionRoute.Vaginal);
                    if (ending == "auto-both")
                        Assert.That(em.System<SharedArousalSystem>().SetArousal((target, b), 100), Is.True);
                }
                if (ending == "continuity")
                    b.SourceProfile = b.SourceProfile.WithPhysiology(new InteractionPhysiology
                        { Reactions = new ReactionOptions { PauseAt = 3, Emotes = true } });
                if (ending == "combat")
                {
                    a.SourceProfile = a.SourceProfile.WithPhysiology(new InteractionPhysiology
                        { KnotSeconds = 12, Capacity = 3, ProductionPerMinute = 60 });
                    b.SourceProfile = b.SourceProfile.WithPhysiology(new InteractionPhysiology { KnotSeconds = 7 });
                    Assert.That(sessions.KnotDuration(source, target), Is.EqualTo(7));
                }
                Assert.That(em.System<SharedArousalSystem>().SetArousal((source, a), 100), Is.True);
                ProtoId<IntimacyActionPrototype> id = "WGVaginalContact";
                var action = proto.Index(id);
                Assert.That(sessions.Available(source, target, action), Is.True);
                Assert.That(sessions.Available(target, source, action), Is.False);
                Assert.That(sessions.Available(source, source, action), Is.False);
                var invite = verbs.GetLocalVerbs(target, source, typeof(InteractionVerb))
                    .Single(v => v.Text == loc.GetString("wg-intimacy-verb"));
                verbs.ExecuteVerb(invite, source, target);
            });
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.IsOpen, "direct session");
            await server.WaitAssertion(() => Assert.That(verbs.GetLocalVerbs(target, source, typeof(InteractionVerb))
                .Single(v => v.Text == loc.GetString("wg-intimacy-verb")).Disabled, Is.True));
            await pair.Client.WaitAssertion(() =>
            {
                ProtoId<ReagentPrototype> id = "WGCum";
                Assert.That(pair.Client.ResolveDependency<IPrototypeManager>().Index(id).LocalizedName,
                    Is.EqualTo(ending == "pregnancy" ? "organic fluid" : "Cum"));
            });
            if (automatic)
                await ExerciseAutomatic();
            else if (ending == "nearby-chat")
                await ExerciseNearbyChat();
            else if (holds)
                await ExerciseHolds();
            else if (ending == "partner-key")
            {
                var gear = em.System<InteractionGearSystem>();
                var hands = em.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>();
                var inventory = em.System<Content.Shared.Inventory.InventorySystem>();
                EntityUid key = default;
                await server.WaitAssertion(() =>
                {
                    key = em.SpawnAttachedTo("WGInteractionKey", player.Map.GridCoords);
                    var belt = em.SpawnAttachedTo("WGInteractionBelt", player.Map.GridCoords);
                    Assert.That(inventory.TryEquip(target, belt, "belt", silent: true), Is.True);
                    Assert.That(hands.TryPickupAnyHand(target, key), Is.True);
                });
                await Command(false, IntimacyCommand.Lock);
                await server.WaitAssertion(() =>
                {
                    Assert.That(hands.TryDrop(target, key), Is.True);
                    var wrong = em.SpawnAttachedTo("WGInteractionKey", player.Map.GridCoords);
                    Assert.That(hands.TryPickupAnyHand(source, wrong), Is.True);
                    sessions.Handle(dummy, new IntimacyRequest(panel.Revision, IntimacyCommand.UnlockPartner));
                    Assert.That(gear.Locked(target), Is.True);
                    Assert.That(hands.TryDrop(source, wrong), Is.True);
                    Assert.That(hands.TryPickupAnyHand(source, key), Is.True);
                });
                await Command(true, IntimacyCommand.UnlockPartner);
                await server.WaitAssertion(() =>
                {
                    Assert.That(gear.Locked(target), Is.False);
                    Assert.That(hands.TryDrop(source, key), Is.True);
                    Assert.That(hands.TryPickupAnyHand(target, key), Is.True);
                });
                await Command(false, IntimacyCommand.Lock);
                await server.WaitPost(() => em.System<SharedCombatModeSystem>().SetInCombatMode(target, true));
                await pair.RunTicksSync(server.Timing.TickRate * 2);
                Assert.That(panel.IsOpen, Is.False);
                await server.WaitAssertion(() =>
                {
                    Assert.That(gear.Locked(target), Is.True);
                    Assert.That(inventory.TryUnequip(target, "belt", silent: true), Is.False);
                    em.System<SharedCombatModeSystem>().SetInCombatMode(target, false);
                    Assert.That(gear.Locked(target), Is.True);
                    em.DeleteEntity(key);
                });
                await pair.RunTicksSync(server.Timing.TickRate * 2);
                await server.WaitAssertion(() => Assert.That(gear.Locked(target), Is.False));
            }
            else if (ending == "block")
            {
                var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                await pair.RunTicksSync(3);
                await pair.Client.WaitAssertion(() => WGButtonTestInput.Click(Find<Button>(ui, "BlockRound")));
                await GenitalConsentTestHelpers.WaitFor(pair, () => !panel.IsOpen, "round block");
                await pair.RunTicksSync(server.Timing.TickRate * 16);
                await server.WaitAssertion(() => Assert.That(verbs.GetLocalVerbs(target, source, typeof(InteractionVerb))
                    .Any(v => v.Text == loc.GetString("wg-intimacy-verb")), Is.False));
            }
            else if (ending == "pregnancy")
            {
                await server.WaitPost(() => sessions.Pleasure(source)!.Adjust(10000));
                await Command(true, IntimacyCommand.Start, "WGVaginalContact");
                var active = panel.Revision;
                await server.WaitAssertion(() =>
                {
                    sessions.Handle(dummy, new IntimacyRequest(active, IntimacyCommand.FinishConceive,
                        route: ConceptionRoute.Anal));
                    Assert.That(em.HasComponent<PrivatePregnancyComponent>(target), Is.False);
                });
                await Command(true, IntimacyCommand.FinishConceive, route: ConceptionRoute.Vaginal);
                await server.WaitAssertion(() => Assert.That(em.HasComponent<PrivatePregnancyComponent>(target), Is.True));
            }
            else if (ending == "friendly")
            {
                var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                int Lines(string text) => ui.GetUIController<ChatUIController>().History
                    .Count(entry => entry.Msg.WrappedMessage.Contains(text));
                (byte, byte) before = default;
                await server.WaitPost(() =>
                {
                    before = (em.GetComponent<GenitalsComponent>(source).Arousal, em.GetComponent<GenitalsComponent>(target).Arousal);
                    sessions.Handle(dummy, new IntimacyRequest(panel.Revision, IntimacyCommand.Start, "WGHeadpat",
                        pace: InteractionPace.Slow, intensity: InteractionIntensity.Gentle));
                });
                await pair.RunTicksSync(server.Timing.TickRate * 5);
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(Lines(loc.GetString("wg-intimacy-manner-Pat-Slow-Gentle")), Is.EqualTo(1));
                    Assert.That(Find<RichTextLabel>(ui, "ActionDescription").GetMessage(),
                        Does.Contain(loc.GetString("wg-intimacy-manner-Pat-Slow-Gentle")));
                });
                // A gesture ends by itself and leaves the session ready for the next action.
                await Command(true, IntimacyCommand.Settle);
                await Command(false, IntimacyCommand.Start, "WGHighFive");
                await pair.RunTicksSync(server.Timing.TickRate * 7);
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(panel.IsOpen, Is.True);
                    Assert.That(Find<ContainerButton>(ui, "TabFavorites").VisibleInTree, Is.True);
                });
                await server.WaitAssertion(() => Assert.That((em.GetComponent<GenitalsComponent>(source).Arousal,
                    em.GetComponent<GenitalsComponent>(target).Arousal), Is.EqualTo(before)));
            }
            else if (ending == "duration")
            {
                // Keep both bodies alive on the unpressurized test grid.
                await server.WaitPost(() =>
                {
                    foreach (var body in new[] { source, target })
                    {
                        em.EnsureComponent<Content.Shared._Shitmed.Body.Components.BreathingImmunityComponent>(body);
                        em.EnsureComponent<Content.Server.Atmos.Components.PressureImmunityComponent>(body);
                        em.EnsureComponent<Content.Shared.Temperature.Components.TemperatureImmunityComponent>(body);
                    }
                });
                await Command(true, IntimacyCommand.Start, "WGEmbrace");
                var started = panel.Revision;
                await pair.RunTicksSync(server.Timing.TickRate * 62);
                await server.WaitAssertion(() =>
                {
                    Assert.That(em.System<Content.Shared.Mobs.Systems.MobStateSystem>().IsAlive(target), Is.True);
                    Assert.That(em.System<Content.Shared.ActionBlocker.ActionBlockerSystem>().CanConsciouslyPerformAction(target), Is.True);
                    Assert.That(em.System<GenitalConsentSystem>().TargetConsents(target), Is.True);
                    Assert.That(sessions.Eligible(target), Is.True, "Target lost eligibility before timeout.");
                    Assert.That(sessions.Eligible(source), Is.True, "Source lost eligibility before timeout.");
                });
                Assert.That(panel.Revision, Is.EqualTo(started));
                await pair.RunTicksSync(server.Timing.TickRate * 120);
                Assert.That(panel.Revision, Is.GreaterThan(started), "Timeout should return both players to idle.");
                await Command(true, IntimacyCommand.Start, "WGEmbrace");
            }
            else
                await ExerciseContact();
        }
        finally
        {
            await server.WaitPost(() =>
            {
                cfg.SetCVar(WolfgateCVars.IntimacyEquipment, false);
                cfg.SetCVar(WolfgateCVars.ReproductionEnabled, false);
                cfg.SetCVar(WolfgateCVars.KnottingEnabled, false);
                cfg.SetCVar(WolfgateCVars.KnottingSeconds, 30);
                if (automatic)
                    cfg.SetCVar(WolfgateCVars.AutomaticClimaxSeconds, 10);
                cfg.SetCVar(WolfgateCVars.IntimacyContinuity, false);
                cfg.SetCVar(WolfgateCVars.IntimacyPairing, false);
                cfg.SetCVar(WolfgateCVars.IntimacyReactions, false);
                cfg.SetCVar(WolfgateCVars.IntimacyPositions, false);
                cfg.SetCVar(WolfgateCVars.IntimacyPhysiology, false);
                cfg.SetCVar(WolfgateCVars.IntimacyFluids, false);
                cfg.SetCVar(WolfgateCVars.ClimaxEnabled, false);
                cfg.SetCVar(WolfgateCVars.IntimacyEnabled, false);
                cfg.SetCVar(WolfgateCVars.NsfwEnabled, true);
            });
            await server.RemoveDummySession(dummy);
        }
        await pair.CleanReturnAsync();

        async Task ExerciseAutomatic()
        {
            await server.WaitPost(() =>
            {
                sessions.Pleasure(source)!.Adjust(10000);
                if (ending == "auto-both")
                    sessions.Pleasure(target)!.Adjust(10000);
            });
            if (ending == "auto-reverse")
                await Command(false, IntimacyCommand.Start, "WGRideVaginal");
            else
                await Command(true, IntimacyCommand.Start, "WGVaginalContact");

            var second = server.Timing.TickRate;
            await pair.RunTicksSync(second);
            await server.WaitAssertion(() => Assert.That(em.GetComponent<GenitalsComponent>(source).Arousal, Is.EqualTo(100)));
            if (ending == "auto-pause")
            {
                await Command(false, IntimacyCommand.Pause);
                await pair.RunTicksSync(3 * second);
                await server.WaitAssertion(() => Assert.That(em.HasComponent<PrivateFluidComponent>(target), Is.False));
                await Command(false, IntimacyCommand.Resume);
                await pair.RunTicksSync(second);
                await server.WaitAssertion(() => Assert.That(em.GetComponent<GenitalsComponent>(source).Arousal, Is.EqualTo(100)));
            }
            if (ending == "auto-preset")
            {
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(panel.Revision,
                    IntimacyCommand.SetFinish, finish: new InteractionFinish(IntimacyCommand.FinishExternal))));
                await pair.RunTicksSync(3 * second);
                await server.WaitAssertion(() =>
                {
                    Assert.That(em.HasComponent<PrivatePregnancyComponent>(target), Is.False);
                    Assert.That(em.GetComponent<PrivateFluidComponent>(target).BodyStain, Is.Not.Null);
                    Assert.That(em.GetComponent<PrivateFluidComponent>(target).Internal.Volume.Int(), Is.Zero);
                    sessions.Pleasure(target)!.Adjust(5000);
                });
                var going = sessions.Pleasure(target)!.Value;
                await pair.RunTicksSync(2 * second);
                await server.WaitAssertion(() => Assert.That(sessions.Pleasure(target)!.Value, Is.GreaterThan(going),
                    "The action continues for the partner."));
                return;
            }
            if (ending == "auto-hold")
            {
                var stamina = em.System<Content.Shared.Damage.Systems.StaminaSystem>();
                await server.WaitAssertion(() =>
                {
                    var before = stamina.GetStaminaDamage(source);
                    var request = new IntimacyRequest(panel.Revision, IntimacyCommand.HoldBack);
                    sessions.Handle(dummy, request);
                    sessions.Handle(dummy, request);
                    Assert.That(stamina.GetStaminaDamage(source), Is.EqualTo(before + 10).Within(1f), "One delay a second.");
                });
                await pair.RunTicksSync(3 * second);
                await server.WaitAssertion(() => Assert.That(sessions.Pleasure(source)!.Value, Is.EqualTo(100)));
                await pair.RunTicksSync(4 * second);
                await server.WaitAssertion(() => Assert.That(sessions.Pleasure(source)!.Value, Is.LessThan(100)));
                return;
            }
            if (ending == "auto-together")
            {
                await Command(true, IntimacyCommand.Climax);
                await server.WaitPost(() => sessions.Pleasure(target)!.Adjust(10000));
                await Command(false, IntimacyCommand.Climax);
                await pair.Client.WaitAssertion(() =>
                {
                    var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                    Assert.That(ui.GetUIController<ChatUIController>().History.Any(entry =>
                        entry.Msg.WrappedMessage.Contains("climax together")), Is.True);
                    Assert.That(Descendants(ui.WindowRoot.Children.Single(c => c.Name == "PrivateInteraction"))
                        .Any(c => c.Name == "DecisionStop"), Is.False, "A shared climax closes the scene.");
                });
                return;
            }
            if (ending == "auto-opt-out")
                await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy", "WGIntimacyFluids");
            if (ending == "auto-manual")
                await Command(true, IntimacyCommand.Climax);
            await pair.RunTicksSync(2 * second);
            await server.WaitAssertion(() =>
            {
                Assert.That(em.GetComponent<GenitalsComponent>(source).Arousal, Is.EqualTo(50));
                Assert.That(sessions.Pleasure(source)!.Value, Is.Zero);
                Assert.That(em.HasComponent<PrivatePregnancyComponent>(target),
                    Is.EqualTo(ending is not ("auto-route" or "auto-opt-out" or "auto-manual")));
                if (ending == "auto-manual")
                {
                    Assert.That(em.HasComponent<PrivateFluidComponent>(target), Is.False);
                    Assert.That(em.GetComponent<PrivateFluidComponent>(source).BodyStain, Is.Not.Null);
                    return;
                }
                var fluid = em.GetComponent<PrivateFluidComponent>(target);
                Assert.That(fluid.Routes, Is.EqualTo(ConceptionRoute.Vaginal));
                Assert.That(fluid.Internal.Volume.Int(), Is.EqualTo(5));
                Assert.That(fluid.Stained, Is.EqualTo(ending == "auto-both"));
                if (ending == "auto-both")
                {
                    Assert.That(em.GetComponent<GenitalsComponent>(target).Arousal, Is.EqualTo(50));
                    Assert.That(sessions.Pleasure(target)!.Value, Is.Zero);
                }
            });
        }

        async Task ExerciseNearbyChat()
        {
            var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
            var observer = await server.AddDummySession("NearbyReader");
            EntityUid viewer = default;
            bool Reads() => sessions.CanReadNearbyChat(viewer, source);
            try
            {
                await server.WaitAssertion(() =>
                {
                    viewer = GenitalConsentTestHelpers.SpawnPresentAdult(em, player.Map.GridCoords);
                    server.PlayerMan.SetAttachedEntity(observer, viewer);
                    GenitalConsentTestHelpers.SetSsd(em, viewer, false);
                    GrantConsent(em, viewer, "WGIntimacy", "WGIntimacyNearbyChat");
                    Assert.That(Reads(), Is.False);
                });
                await pair.Client.WaitAssertion(() => Assert.That(Find<CheckBox>(ui, "ShareNearby").Pressed, Is.False));
                await Command(true, IntimacyCommand.ShareNearby);
                var stale = panel.Revision;
                await server.WaitAssertion(() => Assert.That(Reads(), Is.False, "Both participants must opt in."));
                await Command(false, IntimacyCommand.ShareNearby);
                await pair.Client.WaitAssertion(() => Assert.That(Find<CheckBox>(ui, "ShareNearby").Text,
                    Is.EqualTo(loc.GetString("wg-intimacy-share-active"))));
                await server.WaitAssertion(() =>
                {
                    Assert.That(Reads(), Is.True);
                    Assert.That(sessions.CanReadNearbyChat(target, source), Is.False);
                    GrantConsent(em, viewer, "WGIntimacy", "WGIntimacyNearby");
                    Assert.That(Reads(), Is.False, "Enabling effects alone does not enable messages.");
                    GrantConsent(em, viewer, "WGIntimacy", "WGIntimacyNearbyChat");
                    var transform = em.System<SharedTransformSystem>();
                    var origin = player.Map.GridCoords;
                    transform.SetCoordinates(source, origin);
                    transform.SetCoordinates(target, origin.Offset(Vector2.UnitX));
                    transform.SetCoordinates(viewer, origin.Offset(2f * Vector2.UnitX));
                    Assert.That(Reads(), Is.True, "One tile from the second participant is enough.");
                    transform.SetCoordinates(viewer, origin.Offset(2.01f * Vector2.UnitX));
                    Assert.That(Reads(), Is.False, "Extended interaction reach must not extend chat range.");
                    transform.SetCoordinates(viewer, origin);
                    transform.SetCoordinates(target, origin);
                });
                await Command(false, IntimacyCommand.Start, "WGEmbrace");
                await pair.Client.WaitAssertion(() =>
                {
                    var history = ui.GetUIController<ChatUIController>().History;
                    var normal = history.Last(entry => entry.Msg.MessageColorOverride == Color.FromHex("#D4A6FF")).Msg;
                    Assert.That(normal.Message, Is.EqualTo(loc.GetString("wg-intimacy-share-active")));
                    Assert.That(normal.WrappedMessage, Does.Not.Contain("[font").And.Not.Contain("[bold]"));
                });
                var active = panel.Revision;
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(stale, IntimacyCommand.UnshareNearby)));
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > active, "withdraw nearby sharing");
                await server.WaitAssertion(() => Assert.That(Reads(), Is.False));
                await Command(true, IntimacyCommand.ShareNearby);
                await server.WaitAssertion(() => Assert.That(Reads(), Is.True));
                await Command(false, IntimacyCommand.Discreet);
                await server.WaitAssertion(() => Assert.That(Reads(), Is.False));
                await pair.Client.WaitAssertion(() => Assert.That(Find<CheckBox>(ui, "ShareNearby").Disabled, Is.True));
                await Command(false, IntimacyCommand.Discreet);
                await server.WaitAssertion(() => Assert.That(Reads(), Is.False, "Leaving Discreet must not resume sharing."));
                await Command(false, IntimacyCommand.Stop);

                // Exercise the receiving client's wire format with a name that looks like markup.
                await server.WaitPost(() => em.EntityNetManager!.SendSystemNetworkMessage(
                    new NearbyInteractionLine("wg-intimacy-describe-WGEmbrace", "[bold]Alex", "Sam", false,
                        InteractionIntensity.Gentle), pair.Player!.Channel));
                await pair.RunTicksSync(4);
                await pair.Client.WaitAssertion(() =>
                {
                    var history = ui.GetUIController<ChatUIController>().History;
                    var gentle = history.Last(entry => entry.Msg.Message == loc.GetString("wg-intimacy-chat-nearby")).Msg;
                    Assert.That(gentle.WrappedMessage, Does.StartWith("[font size=10]").And.EndWith("[/font]"));
                    Assert.That(gentle.WrappedMessage, Does.Contain(@"\[bold]Alex"));
                });
            }
            finally
            {
                await server.RemoveDummySession(observer);
            }
        }

        async Task ExerciseHolds()
        {
            var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
            var large = new CharacterSizeMetrics(1.6f, 1.6f, 1.2f, 1.3f);
            var expected = ending switch
            {
                "wall-hold" => PartnerHold.WallSlam,
                "lap-hold" => PartnerHold.Lap,
                "cradle-hold" => PartnerHold.Cradle,
                "back-hold" => PartnerHold.Piggyback,
                "nestle-hold" => PartnerHold.Nestle,
                _ => PartnerHold.NeckLift,
            };
            int Lines() => ui.GetUIController<ChatUIController>().History.Count(entry =>
                entry.Msg.Channel == Content.Shared.Chat.ChatChannel.Emotes
                && entry.Msg.MessageColorOverride == Color.FromHex("#D4A6FF"));
            var before = 0;
            await pair.Client.WaitPost(() => before = Lines());
            var initial = panel.Revision;
            void Request() => sessions.Handle(dummy, new IntimacyRequest(panel.Revision,
                IntimacyCommand.SetHold, hold: expected));
            await server.WaitAssertion(() =>
            {
                Assert.That(IntimacySystem.CanLift(CharacterSizeMetrics.Standard, CharacterSizeMetrics.Standard), Is.False);
                Assert.That(IntimacySystem.CanLift(large, CharacterSizeMetrics.Standard), Is.True);
                Assert.That(IntimacySystem.CanLift(CharacterSizeMetrics.Standard, large), Is.False);
                em.EnsureComponent<BodyRigShapeComponent>(source).Metrics =
                    ending == "cradle-hold" ? CharacterSizeMetrics.Standard : large;
                Request();
            });
            await pair.RunTicksSync(5);
            Assert.That(panel.Revision, Is.EqualTo(initial), "Invalid size, posture or consent must reject the request.");
            await pair.Client.WaitAssertion(() => Assert.That(Lines(), Is.EqualTo(before)));

            EntityUid wall = default;
            await server.WaitAssertion(() =>
            {
                GrantConsent(em, source, "WGIntimacy", "WGIntimacyStrongHolds");
                if (ending == "cradle-hold")
                    em.EnsureComponent<BodyRigShapeComponent>(source).Metrics = large;
                if (ending == "back-hold")
                {
                    em.EnsureComponent<BodyRigShapeComponent>(source).Metrics = CharacterSizeMetrics.Standard;
                    em.EnsureComponent<BodyRigShapeComponent>(target).Metrics = large;
                }
                if (ending == "nestle-hold")
                {
                    var laying = em.System<Content.Shared._White.Standing.SharedLayingDownSystem>();
                    Assert.That(laying.TryLieDown(source), Is.True);
                    Assert.That(laying.TryLieDown(target), Is.True);
                }
                if (ending == "lap-hold")
                {
                    em.EnsureComponent<BodyRigShapeComponent>(source).Metrics = CharacterSizeMetrics.Standard;
                    var chair = em.SpawnAttachedTo("Chair", player.Map.GridCoords);
                    Assert.That(em.System<Content.Shared.Buckle.SharedBuckleSystem>()
                        .TryBuckle(target, target, chair, popup: false), Is.True);
                }
                if (ending == "wall-hold")
                {
                    Request();
                    var grid = player.Map.Grid;
                    em.System<SharedMapSystem>().SetTile(grid.Owner, grid.Comp, new Vector2i(1, 0), player.Map.Tile.Tile);
                    wall = em.SpawnAttachedTo("WallSolid", player.Map.GridCoords.Offset(new Vector2(1.5f, 0.5f)));
                    Assert.That(em.GetComponent<TransformComponent>(wall).Anchored, Is.True);
                    var wallPosition = em.GetComponent<TransformComponent>(wall).Coordinates;
                    em.System<SharedTransformSystem>().SetCoordinates(target, wallPosition.Offset(-Vector2.UnitX * 0.94f));
                    em.System<SharedTransformSystem>().SetCoordinates(source, wallPosition.Offset(-Vector2.UnitX * 1.4f));
                }
                Request();
            });
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > initial, expected.ToString());
            await Command(false, IntimacyCommand.Start, "WGEmbrace");
            var active = panel.Revision;
            await pair.Client.WaitAssertion(() =>
            {
                Assert.That(Lines(), Is.EqualTo(before + 2), "One private line per pose and action.");
                Assert.That(Find<Label>(ui, "HoldStatus").Text, Is.EqualTo(loc.GetString($"wg-intimacy-hold-follow-{expected}")));
                Assert.That(Find<Button>(ui, "ReleasePosition").VisibleInTree, Is.True);
                Assert.That(Find<Button>(ui, "DecisionStop").VisibleInTree, Is.True);
            });
            if (ending == "holds")
            {
                await pair.RunTicksSync(server.Timing.TickRate * 2 + 1);
                await Command(true, IntimacyCommand.Start, "WGHoldHands");
                await pair.Client.WaitAssertion(() => Assert.That(Find<Label>(ui, "HoldStatus").Text,
                    Is.EqualTo(loc.GetString("wg-intimacy-hold-follow-NeckLift"))));
                await Command(false, IntimacyCommand.Pause);
                var paused = panel.Revision;
                await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(
                    new IntimacyRequest(active, IntimacyCommand.ReleaseHold)));
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > paused, "stale release");
                await Command(false, IntimacyCommand.Resume);
                await pair.RunTicksSync(server.Timing.TickRate + 1);
                var released = panel.Revision;
                await server.WaitPost(Request);
                await pair.RunTicksSync(5);
                Assert.That(panel.Revision, Is.EqualTo(released), "The released partner cannot immediately reapply the pose.");
            }
            else
            {
                await server.WaitPost(() =>
                {
                    if (ending == "wall-hold")
                        em.DeleteEntity(wall);
                    else if (ending == "nestle-hold")
                        Assert.That(em.System<Content.Shared._White.Standing.SharedLayingDownSystem>().TryStandUp(source), Is.True);
                    else
                        em.EnsureComponent<BodyRigShapeComponent>(source).Metrics =
                            ending == "cradle-hold" ? CharacterSizeMetrics.Standard : large;
                });
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > active, "automatic hold release");
            }
            await pair.Client.WaitAssertion(() =>
            {
                Assert.That(Find<Button>(ui, "DecisionStop").VisibleInTree, Is.True);
                Assert.That(Find<Button>(ui, "ReleasePosition").VisibleInTree, Is.False);
                Assert.That(Lines(), Is.EqualTo(before + (ending == "holds" ? 4 : 3)), "Release once, never on refresh.");
            });
            await Command(false, IntimacyCommand.Stop);
        }

        async Task ExerciseContact()
        {
            if (ending == "release")
            {
                var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                await pair.RunTicksSync(3);
                await pair.Client.WaitAssertion(() => WGButtonTestInput.Click(Find<ContainerButton>(ui, "TabBoundaries")));
                await pair.RunTicksSync(2);
                var idle = panel.Revision;
                await pair.Client.WaitAssertion(() => WGButtonTestInput.Click(Find<CheckBox>(ui, "AllowInternal")));
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > idle, "blocking internal offers");
                var blocked = panel.Revision;
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(blocked,
                    IntimacyCommand.Start, "WGVaginalContact")));
                await pair.RunTicksSync(6);
                Assert.That(panel.Revision, Is.EqualTo(blocked), "Direct requests must respect the recipient's boundary.");
                await pair.Client.WaitAssertion(() =>
                {
                    var toggle = Find<CheckBox>(ui, "AllowInternal");
                    Assert.That(toggle.Pressed, Is.False);
                    WGButtonTestInput.Click(toggle);
                });
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > blocked, "allowing internal offers");
                var restored = panel.Revision;
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(restored,
                    IntimacyCommand.Start, "WGVaginalContact", pace: (InteractionPace) 255)));
                await pair.RunTicksSync(5);
                Assert.That(panel.Revision, Is.EqualTo(restored));
            }
            if (ending == "roles")
            {
                await Command(true, IntimacyCommand.Discreet);
                await server.WaitAssertion(() =>
                    Assert.That(em.System<SharedArousalSystem>().SetArousal((source, em.GetComponent<GenitalsComponent>(source)), 0), Is.True));
            }
            if (ending is not ("roles" or "stale-stop"))
                await server.WaitPost(() => sessions.Pleasure(source)!.Adjust(10000));
            await Command(true, IntimacyCommand.Start, "WGVaginalContact");
            if (ending == "stale-stop")
            {
                var active = panel.Revision;
                await Command(true, IntimacyCommand.Discreet);
                var refreshed = panel.Revision;
                await server.WaitPost(() => sessions.Handle(player.Session, new IntimacyRequest(active, IntimacyCommand.Stop)));
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > refreshed, "stale Stop");
                var stopped = panel.Revision;
                await pair.RunTicksSync(server.Timing.TickRate * 3);
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(stopped, IntimacyCommand.Start,
                    "WGVaginalContact")));
                await pair.RunTicksSync(6);
                Assert.That(panel.Revision, Is.EqualTo(stopped), "The stopped partner cannot immediately restart.");
                await server.WaitAssertion(() =>
                {
                    Assert.That(Joined(), Is.False);
                    Assert.That(em.HasComponent<PrivateFluidComponent>(target), Is.False);
                    Assert.That(em.GetComponent<GenitalsComponent>(target).Arousal, Is.Zero);
                });
                return;
            }
            if (ending == "roles")
            {
                await GenitalConsentTestHelpers.WaitFor(pair,
                    () => em.GetComponent<GenitalsComponent>(source).Arousal > 0, "first paired action tick");
                await server.WaitAssertion(() =>
                {
                    var lead = em.GetComponent<GenitalsComponent>(source);
                    Assert.That(lead.Arousal, Is.EqualTo(5));
                    Assert.That(sessions.Pleasure(source)!.Value, Is.EqualTo(2));
                    Assert.That(sessions.Pleasure(target)!.Value, Is.EqualTo(3));
                    sessions.Pleasure(source)!.Adjust(10000);
                    Assert.That(em.GetComponent<GenitalsComponent>(target).Arousal, Is.EqualTo(6));
                    var stamina = em.System<Content.Shared.Damage.Systems.StaminaSystem>();
                    Assert.That(stamina.GetStaminaDamage(source), Is.GreaterThan(stamina.GetStaminaDamage(target)));
                    Assert.That(em.System<SharedArousalSystem>().SetArousal((source, lead), 100), Is.True);
                });
                await pair.Client.WaitAssertion(() =>
                {
                    var effects = pair.Client.ResolveDependency<Robust.Client.Graphics.IOverlayManager>()
                        .GetOverlay<Content.Client._WG.Intimacy.InteractionOverlay>();
                    Assert.That(effects.Cues, Is.Empty, "Discreet mode suppresses cues on the receiving client.");
                });
            }
            if (ending == "continuity")
            {
                var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                var active = panel.Revision;
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > active, "threshold pause");
                await pair.RunTicksSync(3);
                await pair.Client.WaitAssertion(() => Assert.That(Find<Button>(ui, "ControlResume").VisibleInTree, Is.True));
                await Command(true, IntimacyCommand.Pause);
                await Command(false, IntimacyCommand.Resume);
                await pair.RunTicksSync(95);
                await server.WaitAssertion(() => Assert.That(em.GetComponent<GenitalsComponent>(target).Arousal, Is.EqualTo(6)));
                await Command(true, IntimacyCommand.Resume);
                var resumed = panel.Revision;
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(resumed, IntimacyCommand.Arrange,
                    stance: PairPose.Lap)));
                await pair.RunTicksSync(4);
                Assert.That(panel.Revision, Is.EqualTo(resumed), "A lap needs a seated partner.");
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(resumed, IntimacyCommand.Arrange,
                    stance: PairPose.Facing, embrace: true)));
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > resumed, "direct pose change");
                await pair.RunTicksSync(5);
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(Find<Button>(ui, "ReleasePosition").VisibleInTree, Is.True);
                    WGButtonTestInput.Click(Find<ContainerButton>(ui, "MoreActions"));
                    Assert.That(Find<Button>(ui, "DecisionStop").VisibleInTree, Is.True);
                });
                await pair.RunTicksSync(3);
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(Find<ContainerButton>(ui, "TabFavorites").VisibleInTree, Is.True);
                    Assert.That(Find<ContainerButton>(ui, "TabBoundaries").VisibleInTree, Is.False);
                    Assert.That(Find<Button>(ui, "ControlPause").GlobalPosition.Y,
                        Is.EqualTo(Find<Button>(ui, "DecisionStop").GlobalPosition.Y).Within(2));
                });
                // A partner's changes must not close the catalogue or refill the clock.
                var time = Find<ProgressBar>(ui, "TimeLeft").Value;
                await Command(true, IntimacyCommand.ShareNearby);
                await Command(true, IntimacyCommand.UnshareNearby);
                await pair.RunTicksSync(3);
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(Find<ContainerButton>(ui, "TabFavorites").VisibleInTree, Is.True);
                    Assert.That(Find<ProgressBar>(ui, "TimeLeft").Value, Is.LessThanOrEqualTo(time));
                    WGButtonTestInput.Click(Find<ContainerButton>(ui, "MoreActions"));
                });
                await pair.RunTicksSync(3);
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(Find<ContainerButton>(ui, "TabFavorites").VisibleInTree, Is.False);
                    Assert.That(Find<Button>(ui, "ControlPause").VisibleInTree, Is.True);
                });
                await Command(true, IntimacyCommand.Start, "WGSettle");
                await pair.RunTicksSync(4);
                await pair.Client.WaitAssertion(() => Assert.That(Find<Button>(ui, "DecisionStop").VisibleInTree, Is.True));
                await pair.RunTicksSync(165);
                await Command(true, IntimacyCommand.Start, "WGVaginalContact");
            }
            if (ending is "timeout" or "opt-out")
            {
                var old = panel.Revision;
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(old,
                    IntimacyCommand.Arrange, stance: PairPose.Facing, embrace: true)));
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > old, "stance before climax");
            }
            if (ending == "skip")
                await Command(true, IntimacyCommand.ToggleKnot);
            if (ending == "tune")
            {
                var old = panel.Revision;
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(old,
                    IntimacyCommand.Tune, pace: InteractionPace.Quick, intensity: InteractionIntensity.Strong)));
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > old, "live adjustment");
                await pair.RunTicksSync(3);
                var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(Find<Button>(ui, "PaceQuick").Pressed, Is.True);
                    Assert.That(Find<Button>(ui, "IntensityStrong").Pressed, Is.True);
                    Assert.That(Find<RichTextLabel>(ui, "ActionDescription").GetMessage(), Does.Contain("[bold]"));
                });
                await Command(false, IntimacyCommand.Discreet);
                await Command(false, IntimacyCommand.Discreet);
                await pair.RunTicksSync(68);
                await pair.Client.WaitAssertion(() => Assert.That(ui.GetUIController<ChatUIController>().History
                    .Count(entry => entry.Msg.WrappedMessage.Contains(loc.GetString("wg-intimacy-manner-Body-Quick-Strong"))),
                    Is.EqualTo(1), "A settled rhythm is described once."));
                await server.WaitAssertion(() =>
                {
                    Assert.That(em.GetComponent<GenitalsComponent>(target).Arousal, Is.GreaterThanOrEqualTo(7));
                    Assert.That(em.GetComponent<GenitalsComponent>(source).Arousal, Is.EqualTo(100));
                });
            }
            var route = ending switch
            {
                "oral" => ConceptionRoute.Oral,
                "anal" => ConceptionRoute.Anal,
                _ => ConceptionRoute.None,
            };
            if (route != ConceptionRoute.None)
            {
                var active = panel.Revision;
                await server.WaitPost(() => sessions.Handle(dummy, new IntimacyRequest(active,
                    IntimacyCommand.FinishInternal, route: ConceptionRoute.All)));
                await pair.RunTicksSync(4);
                Assert.That(panel.Revision, Is.EqualTo(active));
            }
            int PrivateLines() => pair.Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>()
                .History.Count(entry => entry.Msg.Channel == Content.Shared.Chat.ChatChannel.Emotes
                    && entry.Msg.MessageColorOverride == Color.FromHex("#D4A6FF"));
            var beforeFinish = 0;
            if (ending is "timeout" or "opt-out")
                await pair.Client.WaitPost(() => beforeFinish = PrivateLines());

            if (ending == "external")
            {
                // The clock stands still while paused.
                await Command(true, IntimacyCommand.Pause);
                var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                await pair.RunTicksSync(3);
                var held = 0f;
                await pair.Client.WaitPost(() => held = Find<ProgressBar>(ui, "TimeLeft").Value);
                await pair.RunTicksSync(server.Timing.TickRate * 4);
                await pair.Client.WaitAssertion(() =>
                    Assert.That(Find<ProgressBar>(ui, "TimeLeft").Value, Is.EqualTo(held).Within(0.2f)));
                await Command(true, IntimacyCommand.Resume);
            }
            await Command(true, ending switch
            {
                "external" => IntimacyCommand.FinishExternal,
                "face" => IntimacyCommand.FinishFace,
                _ => IntimacyCommand.FinishInternal,
            }, route: route);
            await pair.Client.WaitAssertion(() =>
            {
                var effects = pair.Client.ResolveDependency<Robust.Client.Graphics.IOverlayManager>()
                    .GetOverlay<Content.Client._WG.Intimacy.InteractionOverlay>();
                var pours = effects.Cues.Where(c => c.Cue.Effect == InteractionEffect.Pour).ToArray();
                var drips = effects.Cues.Where(c => c.Cue.Effect == InteractionEffect.Dribble).ToArray();
                var external = ending is "face" or "external";
                Assert.That(pours, Has.Length.EqualTo(external ? 1 : 0));
                if (external || ending is "roles" or "no-fluid")
                    Assert.That(drips, Is.Empty);
                else
                {
                    Assert.That(drips, Has.Length.EqualTo(1));
                    Assert.That(drips[0].Cue.Route, Is.EqualTo(route == ConceptionRoute.None ? ConceptionRoute.Vaginal : route));
                    Assert.That(drips[0].Cue.Sound, Is.EqualTo(ending == "oral"
                        ? InteractionSound.OralFinish : InteractionSound.InternalFinish));
                }
            });
            await server.WaitAssertion(() =>
            {
                Assert.That(Joined(), Is.EqualTo(ending is not ("opt-out" or "external" or "face" or "skip")));
                Assert.That(em.HasComponent<PrivatePregnancyComponent>(target), Is.False);
                Assert.That(em.HasComponent<PrivateFluidComponent>(target), Is.EqualTo(ending != "no-fluid"));
                Assert.That(em.HasComponent<PrivateFluidComponent>(source), Is.False);
            });
            if (ending == "combat")
            {
                await server.WaitAssertion(() =>
                {
                    Assert.That(em.GetComponent<PrivateFluidComponent>(target).Internal.Volume.Int(), Is.EqualTo(3));
                    Assert.That(fluids.CanDeposit(source, target), Is.False);
                    em.System<SharedCombatModeSystem>().SetInCombatMode(target, true);
                });
                await GenitalConsentTestHelpers.WaitFor(pair, () => !panel.IsOpen && !Joined(), "combat release");
                await pair.RunTicksSync(65);
                await server.WaitAssertion(() => Assert.That(fluids.CanDeposit(source, target), Is.True));
            }
            if (ending == "hit")
            {
                await server.WaitPost(() =>
                {
                    ProtoId<DamageTypePrototype> blunt = "Blunt";
                    em.System<DamageableSystem>().TryChangeDamage(target, new DamageSpecifier(proto.Index(blunt), 1),
                        origin: source);
                });
                await GenitalConsentTestHelpers.WaitFor(pair, () => !panel.IsOpen && !Joined(), "incoming hit");
            }
            if (ending == "withdraw")
            {
                await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle);
                await GenitalConsentTestHelpers.WaitFor(pair, () => !panel.IsOpen && !em.HasComponent<PrivateFluidComponent>(target),
                    "consent withdrawal to clear the session and deposits");
            }
            if (ending == "tune")
            {
                await Command(false, IntimacyCommand.AttachedTouch);
                await pair.RunTicksSync(3);
                var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                await pair.Client.WaitAssertion(() => Assert.That(Find<Button>(ui, "ControlAttachedRest").VisibleInTree, Is.True));
                await Command(true, IntimacyCommand.AttachedRest);
                await Command(false, IntimacyCommand.Stop);
            }
            if (ending is "release" or "no-fluid" or "anal" or "oral" or "roles" or "continuity")
                await Command(false, IntimacyCommand.Stop);
            if (ending is "timeout" or "opt-out")
            {
                var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
                var client = pair.Client.EntMan;
                var first = client.GetEntity(em.GetNetEntity(source));
                var second = client.GetEntity(em.GetNetEntity(target));
                if (ending == "opt-out")
                    await Command(false, IntimacyCommand.Settle);
                int Depth(EntityUid entity) => client.GetComponent<SpriteComponent>(entity).DrawDepth;
                var initial = 0;
                await pair.RunTicksSync(3);
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(Find<Button>(ui, "ReleasePosition").VisibleInTree, Is.True);
                    initial = Depth(first);
                });
                async Task Layer(InteractionLayer layer)
                {
                    var revision = panel.Revision;
                    await server.WaitPost(() => sessions.Handle(dummy,
                        new IntimacyRequest(revision, IntimacyCommand.SetLayer, layer: layer)));
                    await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > revision, "change sprite order");
                    await pair.RunTicksSync(3);
                }

                await Layer(InteractionLayer.Self);
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(Depth(first), Is.GreaterThan(Depth(second)));
                });
                await Layer(InteractionLayer.Partner);
                await pair.Client.WaitAssertion(() => Assert.That(Depth(second), Is.GreaterThan(Depth(first))));
                await Layer(InteractionLayer.Automatic);
                if (ending == "timeout")
                    await GenitalConsentTestHelpers.WaitFor(pair, () => !Joined(), "timed release");
                await pair.RunTicksSync(4);
                await pair.Client.WaitAssertion(() =>
                {
                    Assert.That(Depth(first), Is.EqualTo(initial));
                    Assert.That(PrivateLines() - beforeFinish, Is.EqualTo(ending == "timeout" ? 1 : 0),
                        "One knot message on attachment, none for opt-out or subsequent layer changes.");
                    WGButtonTestInput.Click(Find<Button>(ui, "ReleasePosition"));
                });
                await pair.RunTicksSync(8);
                await pair.Client.WaitAssertion(() => Assert.That(Find<Button>(ui, "ReleasePosition").VisibleInTree, Is.False));
            }
            if (ending == "disable")
                await server.WaitPost(() => cfg.SetCVar(WolfgateCVars.NsfwEnabled, false));

            await server.WaitAssertion(() =>
            {
                Assert.That(Joined(), Is.False);
                if (ending is "combat" or "hit")
                    return;
                if (ending == "face")
                {
                    var face = em.GetComponent<PrivateFluidComponent>(target);
                    Assert.That(face.FaceStain, Is.Not.Null);
                    Assert.That(face.BodyStain, Is.Null);
                    Assert.That(face.Internal.Volume.Int(), Is.Zero);
                    fluids.Wash(target);
                    Assert.That(em.HasComponent<PrivateFluidComponent>(target), Is.False);
                    return;
                }
                if (ending == "external")
                {
                    var stain = em.GetComponent<PrivateFluidComponent>(target);
                    Assert.That(stain.BodyStain, Is.Not.Null);
                    Assert.That(stain.FaceStain, Is.Null);
                    Assert.That(stain.Internal.Volume.Int(), Is.Zero);
                    Assert.That(fluids.Handle(target, IntimacyCommand.Wipe), Is.True);
                    Assert.That(em.HasComponent<PrivateFluidComponent>(target), Is.False);
                    return;
                }
                if (ending is "disable" or "withdraw" or "no-fluid")
                {
                    Assert.That(em.HasComponent<PrivateFluidComponent>(target), Is.False);
                    return;
                }

                fluids.Wash(target);
                var fluid = em.GetComponent<PrivateFluidComponent>(target);
                Assert.That(fluid.Routes, Is.EqualTo(route == ConceptionRoute.None ? ConceptionRoute.Vaginal : route));
                Assert.That(fluid.Internal.Volume.Int(), Is.EqualTo(5));
                Assert.That(fluid.Internal.GetTotalPrototypeQuantity("WGCum").Int(), Is.EqualTo(5));
                Assert.That(fluids.Handle(target, IntimacyCommand.ReleaseFluid), Is.True);
                Assert.That(fluid.Routes, Is.EqualTo(ConceptionRoute.None));
                Assert.That(fluid.BodyStain is { Clear: false }, Is.True);
                Assert.That(fluid.Internal.Volume.Int(), Is.Zero);
                Assert.That(fluids.Handle(target, IntimacyCommand.Wipe), Is.True);
                Assert.That(em.HasComponent<PrivateFluidComponent>(target), Is.False);
                Assert.That(fluids.FloorUnits(source, spill: true), Is.EqualTo(5));

                var query = em.EntityQueryEnumerator<SolutionComponent>();
                Solution spill = null;
                while (query.MoveNext(out _, out var solution))
                {
                    if (solution.Solution.GetTotalPrototypeQuantity("WGCum") > 0)
                    {
                        spill = solution.Solution;
                        break;
                    }
                }
                Assert.That(spill, Is.Not.Null);
                Assert.That(spill!.GetTotalPrototypeQuantity("WGCum").Int(), Is.EqualTo(5));
                spill.AddReagent("Water", 1);
                cfg.SetCVar(WolfgateCVars.IntimacyFluids, false);
                Assert.That(spill.GetTotalPrototypeQuantity("WGCum").Int(), Is.Zero);
                Assert.That(spill.GetTotalPrototypeQuantity("Water").Int(), Is.EqualTo(1));
            });
        }
    }

    [TestCase("ADTSofaBlackMiddle", PositionChange.Recline)]
    [TestCase("Bed", PositionChange.Bed)]
    [TestCase("Table", PositionChange.Table)]
    public async Task NearbyFurniture(string prototype, PositionChange move)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var player = await GenitalConsentTestHelpers.AttachToNewBody(pair);
        var panel = pair.Client.EntMan.System<ClientPanel>();
        var loc = server.ResolveDependency<ILocalizationManager>();
        var verbs = em.System<SharedVerbSystem>();
        EntityUid furniture = default;

        try
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, true);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPositions, true);
            });
            await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy");
            await server.WaitPost(() =>
            {
                furniture = em.SpawnAttachedTo(prototype, player.Map.GridCoords);
                if (move == PositionChange.Table)
                {
                    // The single-tile test grid needs an adjacent tile to climb from.
                    var grid = player.Map.Grid;
                    em.System<SharedMapSystem>().SetTile(grid.Owner, grid.Comp, new Vector2i(1, 0), player.Map.Tile.Tile);
                    em.System<GravitySystem>().EnableGravity(grid.Owner, em.EnsureComponent<GravityComponent>(grid.Owner));
                    var obstacle = em.GetComponent<TransformComponent>(furniture).Coordinates;
                    em.System<SharedTransformSystem>().SetCoordinates(player.Body, obstacle.Offset(Vector2.UnitX * 1.15f));
                    em.System<SharedGravitySystem>().RefreshWeightless(player.Body);
                }
                var verb = verbs.GetLocalVerbs(player.Body, player.Body, typeof(InteractionVerb))
                    .Single(v => v.Text == loc.GetString("wg-intimacy-self"));
                verbs.ExecuteVerb(verb, player.Body, player.Body);
            });
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.IsOpen, "private panel");
            var idle = panel.Revision;
            if (move == PositionChange.Table)
            {
                await server.WaitAssertion(() =>
                {
                    var climb = em.System<ClimbSystem>();
                    var table = em.GetComponent<ClimbableComponent>(furniture);
                    Assert.That(climb.CanVault(table, player.Body, furniture, out _), Is.False);
                    Assert.That(climb.TryClimb(player.Body, player.Body, furniture, out _), Is.False);
                    em.System<IntimacySystem>().Handle(player.Session, new IntimacyRequest(idle,
                        IntimacyCommand.Position, position: PositionChange.Table));
                });
                await pair.RunTicksSync(20); // Let the half-second posture cooldown expire before trying again.
                Assert.That(panel.Revision, Is.EqualTo(idle), "The panel must reject the same out-of-range table.");
                await server.WaitAssertion(() =>
                {
                    var obstacle = em.GetComponent<TransformComponent>(furniture).Coordinates;
                    em.System<SharedTransformSystem>().SetCoordinates(player.Body, obstacle.Offset(Vector2.UnitX));
                    Assert.That(em.System<ClimbSystem>().CanVault(em.GetComponent<ClimbableComponent>(furniture),
                        player.Body, furniture, out _), Is.True);
                });
            }
            await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(
                new IntimacyRequest(idle, IntimacyCommand.Position, position: move)));
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > idle, prototype);
            if (move == PositionChange.Table)
            {
                await pair.RunTicksSync(115);
                await server.WaitAssertion(() => Assert.That(em.GetComponent<ClimbingComponent>(player.Body).IsClimbing,
                    Is.True));
            }
            else
            {
                await server.WaitAssertion(() =>
                {
                    Assert.That(em.GetComponent<BuckleComponent>(player.Body).BuckledTo, Is.EqualTo(furniture));
                    Assert.That(em.GetComponent<StandingStateComponent>(player.Body).CurrentState,
                        Is.EqualTo(StandingState.Lying));
                });
            }
        }
        finally
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPositions, false);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, false);
            });
        }
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SearchAndAdjustProposal(bool custom)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var em = server.EntMan;
        var player = await GenitalConsentTestHelpers.AttachToNewBody(pair);
        var ui = client.ResolveDependency<IUserInterfaceManager>();
        var panel = client.EntMan.System<ClientPanel>();
        var loc = server.ResolveDependency<ILocalizationManager>();
        var verbs = em.System<SharedVerbSystem>();

        async Task Select(string field, string key)
        {
            await client.WaitAssertion(() => WGButtonTestInput.Click(Find<OptionButton>(ui, field)));
            await pair.RunTicksSync(3);
            await client.WaitAssertion(() =>
            {
                var buttons = Descendants(ui.ModalRoot).OfType<Button>().Where(b => b.VisibleInTree).ToArray();
                Assert.That(buttons.Select(b => b.Text), Does.Contain(loc.GetString(key)), field);
                WGButtonTestInput.Click(buttons.Single(b => b.Text == loc.GetString(key)));
            });
            await pair.RunTicksSync(3);
        }

        try
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, true);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPhysiology, custom);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPositions, custom);
                var grid = player.Map.Grid.Owner;
                em.System<GravitySystem>().EnableGravity(grid, em.EnsureComponent<GravityComponent>(grid));
                em.System<SharedGravitySystem>().RefreshWeightless(player.Body);
            });
            // Let the zero-gravity bob finish before measuring the interaction's sprite offset.
            await pair.RunTicksSync(135);
            await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy");
            await server.WaitPost(() =>
            {
                var anatomy = SetMirror(em, player.Body, penis: new GenitalOrganState { Shape = PenisHuman, Step = 1, LengthCm = 15 },
                    vagina: custom ? new GenitalOrganState { Shape = VaginaHuman, Step = 1 } : null);
                anatomy.SourceProfile = GenitalProfile.Empty.WithPhysiology(new InteractionPhysiology
                    { Sensitivity = 50, PreferredIntensity = InteractionIntensity.Gentle, DecayPerMinute = 60 });
                if (custom)
                    em.SpawnAttachedTo("Chair", player.Map.GridCoords);
                var verb = verbs.GetLocalVerbs(player.Body, player.Body, typeof(InteractionVerb))
                    .Single(v => v.Text == loc.GetString("wg-intimacy-self"));
                verbs.ExecuteVerb(verb, player.Body, player.Body);
            });
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.IsOpen, "private panel");
            await pair.RunTicksSync(3);
            if (custom)
            {
                await Select("Position", "wg-intimacy-position-Sit");
                await GenitalConsentTestHelpers.WaitFor(pair,
                    () => em.GetComponent<BuckleComponent>(player.Body).Buckled, "sitting on chair");
                await server.WaitAssertion(() => Assert.That(em.GetComponent<StandingStateComponent>(player.Body).CurrentState,
                    Is.EqualTo(StandingState.Standing)));
                await pair.RunTicksSync(45);
                await Select("Position", "wg-intimacy-position-Leave");
                await GenitalConsentTestHelpers.WaitFor(pair,
                    () => !em.GetComponent<BuckleComponent>(player.Body).Buckled, "leaving chair");
                await pair.RunTicksSync(40);
                await Select("Position", "wg-intimacy-position-Lie");
                await GenitalConsentTestHelpers.WaitFor(pair,
                    () => em.GetComponent<StandingStateComponent>(player.Body).CurrentState == StandingState.Lying, "lying down");
                await pair.RunTicksSync(40);
                await Select("Position", "wg-intimacy-position-Stand");
                await pair.RunTicksSync(110);
                await server.WaitAssertion(() => Assert.That(em.GetComponent<StandingStateComponent>(player.Body).CurrentState,
                    Is.EqualTo(StandingState.Standing)));
            }
            var idle = panel.Revision;
            if (custom)
            {
                await client.WaitPost(() =>
                {
                    var window = ui.WindowRoot.Children.Single(c => c.Name == "PrivateInteraction");
                    window.SetSize = window.MinSize;
                });
                await pair.RunTicksSync(3);
            }
            await client.WaitAssertion(() =>
            {
                Assert.That(Find<Button>(ui, "ResetFilters").Disabled, Is.True);
            });
            await Select("ActionGroup", "wg-intimacy-group-Intimate");
            await client.WaitAssertion(() =>
            {
                Assert.That(Find<OptionButton>(ui, "ActionGroup").SelectedId, Is.EqualTo((int) IntimacyGroup.Intimate + 1));
                Find<LineEdit>(ui, "ActionSearch").SetText("unmatched-query", true);
                Assert.That(Find<Label>(ui, "MatchCount").Text, Does.StartWith("0 /"));
                Assert.That(Find<Button>(ui, "ResetFilters").Disabled, Is.False);
                WGButtonTestInput.Click(Find<Button>(ui, "ResetFilters"));
            });
            await pair.RunTicksSync(3);
            await client.WaitAssertion(() =>
            {
                Assert.That(Find<OptionButton>(ui, "ActionGroup").SelectedId, Is.Zero);
                Assert.That(Find<LineEdit>(ui, "ActionSearch").Text, Is.Empty);
                Assert.That(Find<Button>(ui, "ResetFilters").Disabled, Is.True);
            });
            await Select("TargetRegion", "wg-intimacy-region-Groin");
            await Select("ActionGroup", "wg-intimacy-group-Intimate");
            await client.WaitAssertion(() => Find<LineEdit>(ui, "ActionSearch")
                .SetText(loc.GetString("wg-intimacy-region-Groin") + " " + loc.GetString("wg-intimacy-contact"), true));
            await pair.RunTicksSync(3);
            await client.WaitAssertion(() =>
            {
                var window = ui.WindowRoot.Children.Single(c => c.Name == "PrivateInteraction");
                Assert.That(Descendants(window).Any(c => c.Name is "WGManualContact" or "WGMassage"), Is.False);
            });
            await pair.RunTicksSync(3);
            await client.WaitAssertion(() =>
            {
                Assert.That(Find<Button>(ui, custom ? "IntensityGentle" : "IntensityNormal").Pressed, Is.True);
                WGButtonTestInput.Click(Find<Button>(ui, "PaceQuick"));
                WGButtonTestInput.Click(Find<Button>(ui, "IntensityStrong"));
            });
            await pair.RunTicksSync(3);
            if (custom)
                await Select("MyFocus", "wg-intimacy-site-Vagina");
            var clientBody = pair.ToClientUid(player.Body);
            var position = Vector2.Zero;
            var rotation = Angle.Zero;
            await client.WaitAssertion(() =>
            {
                Assert.That(panel.Revision, Is.EqualTo(idle));
                var list = Find<ScrollContainer>(ui, "ActionList");
                Assert.That(list.Height, Is.GreaterThan(100));
                var right = list.GlobalPosition.X + list.Width;
                Assert.That(Find<Button>(ui, "ResetFilters").GlobalRect.Right, Is.LessThanOrEqualTo(right + 1));
                Assert.That(Find<Button>(ui, "IntensityStrong").GlobalRect.Right, Is.LessThanOrEqualTo(right + 1));
                Assert.That(Find<ContainerButton>(ui, "WGIntimateContact").ToolTip,
                    Does.Contain(loc.GetString("wg-intimacy-own")));
                var sprite = client.EntMan.GetComponent<SpriteComponent>(clientBody);
                position = sprite.Offset;
                rotation = sprite.Rotation;
                if (custom)
                    Find<LineEdit>(ui, "ActionSearch").ForceSubmitText();
                else
                    WGButtonTestInput.Click(Find<ContainerButton>(ui, "WGIntimateContact"));
            });
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > idle, "the customized action");
            await pair.RunTicksSync(5);
            await client.WaitAssertion(() =>
            {
                var chat = ui.GetUIController<ChatUIController>().History;
                var strong = chat.Last(entry => entry.Msg.MessageColorOverride == Color.FromHex("#D4A6FF")).Msg;
                Assert.That(Find<RichTextLabel>(ui, "ActionDescription").GetMessage(), Does.Contain("[bold]"));
                Assert.That(Find<Button>(ui, "PaceQuick").Pressed, Is.True);
                Assert.That(strong.WrappedMessage, Does.StartWith("[font size=14][bold]").And.EndWith("[/bold][/font]"));
                var sprite = client.EntMan.GetComponent<SpriteComponent>(clientBody);
                var layers = sprite.AllLayers.OfType<SpriteComponent.Layer>().ToArray();
                var before = layers.Select(layer => (layer.Offset, layer.Rotation, layer.Color)).ToArray();
                Assert.That(before, Is.Not.Empty);
                panel.FrameUpdate(1f / 30f);
                Assert.That(layers.Select(layer => (layer.Offset, layer.Rotation, layer.Color)), Is.EqualTo(before));
                if (custom)
                {
                    Assert.That(Vector2.Distance(sprite.Offset, position), Is.InRange(0.00001f, 0.05001f));
                    Assert.That(System.Math.Abs((sprite.Rotation - rotation).Theta),
                        Is.InRange(0.00001, Angle.FromDegrees(1).Theta));
                }
                else
                {
                    Assert.That(sprite.Offset, Is.EqualTo(position));
                    Assert.That(sprite.Rotation, Is.EqualTo(rotation));
                }
            });
            await GenitalConsentTestHelpers.WaitFor(pair,
                () => em.GetComponent<GenitalsComponent>(player.Body).Arousal > 0, "the first action tick");
            await server.WaitAssertion(() =>
                Assert.That(em.GetComponent<GenitalsComponent>(player.Body).Arousal, Is.EqualTo(custom ? 3 : 6)));
            var active = panel.Revision;
            await client.WaitAssertion(() => WGButtonTestInput.Click(Find<Button>(ui, "DecisionStop")));
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > active, "stop");
            await pair.RunTicksSync(4);
            await client.WaitAssertion(() =>
            {
                panel.FrameUpdate(1f / 30f);
                var sprite = client.EntMan.GetComponent<SpriteComponent>(clientBody);
                Assert.That(sprite.Offset, Is.EqualTo(position));
                Assert.That(sprite.Rotation, Is.EqualTo(rotation));
            });
            if (custom)
            {
                await pair.RunTicksSync(65);
                await server.WaitAssertion(() =>
                    Assert.That(em.GetComponent<GenitalsComponent>(player.Body).Arousal, Is.LessThan(3)));
            }
            await client.WaitAssertion(() => WGButtonTestInput.Click(Find<Button>(ui, "EndSession")));
            await GenitalConsentTestHelpers.WaitFor(pair, () => !panel.IsOpen, "session close");
        }
        finally
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, false);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPositions, false);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPhysiology, false);
            });
        }
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task WorldDestinationRechecksCapacityAndSpendsOnlyTransferredUnits(bool floor)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var player = await GenitalConsentTestHelpers.AttachToNewBody(pair);
        var body = player.Body;
        var panel = pair.Client.EntMan.System<ClientPanel>();
        var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
        var verbs = em.System<SharedVerbSystem>();
        var solutions = em.System<SharedSolutionContainerSystem>();
        var sessions = em.System<IntimacySystem>();
        var loc = server.ResolveDependency<ILocalizationManager>();
        NetEntity vessel = default;
        Solution glass = null;

        async Task Send(IntimacyRequest request)
        {
            await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(request));
            await pair.RunTicksSync(5);
        }

        try
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, true);
                server.CfgMan.SetCVar(WolfgateCVars.ClimaxEnabled, true);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyFluids, true);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPhysiology, true);
            });
            await GenitalConsentTestHelpers.SetPlayerConsent(pair, MasterToggle, "WGIntimacy", "WGIntimacyFluids");
            await server.WaitAssertion(() =>
            {
                var anatomy = SetMirror(em, body, penis: new GenitalOrganState { Shape = PenisHuman, Step = 1, LengthCm = 15 },
                    testicles: new GenitalOrganState(), vagina: new GenitalOrganState { Shape = VaginaHuman, Step = 1 });
                anatomy.SourceProfile = GenitalProfile.Empty.WithPhysiology(new InteractionPhysiology
                    { Capacity = 5, ProductionPerMinute = 0 });
                Assert.That(em.System<SharedArousalSystem>().SetArousal((body, anatomy), 100), Is.True);
                var item = em.SpawnAttachedTo("DrinkGlass", player.Map.GridCoords);
                vessel = em.GetNetEntity(item);
                Assert.That(sessions.ReachableVessel(body, item), Is.True);
                Assert.That(solutions.TryGetRefillableSolution(item, out _, out glass), Is.True);
                Assert.That(sessions.NearbyViewer(body, item, item), Is.False);
                var verb = verbs.GetLocalVerbs(body, body, typeof(InteractionVerb))
                    .Single(v => v.Text == loc.GetString("wg-intimacy-self"));
                verbs.ExecuteVerb(verb, body, body);
            });
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.IsOpen, "private panel");
            await server.WaitPost(() => sessions.Pleasure(body)!.Adjust(10000));
            var idle = panel.Revision;
            await Send(new IntimacyRequest(idle, IntimacyCommand.Start, "WGIntimateContact"));
            Assert.That(panel.Revision, Is.EqualTo(idle), "A dual anatomy requires a single focus.");
            await Send(new IntimacyRequest(idle, IntimacyCommand.Start, "WGIntimateContact", focus: GenitalSlotFlags.Vagina));
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > idle, "chosen focus");
            await pair.RunTicksSync(4);
            var active = panel.Revision;
            await pair.Client.WaitAssertion(() =>
                Assert.That(Find<OptionButton>(ui, "ClimaxDestination").ItemCount, Is.EqualTo(5)));
            if (floor)
            {
                await server.WaitAssertion(() =>
                {
                    var turf = em.System<TurfSystem>();
                    var tile = turf.GetTileRef(em.GetComponent<TransformComponent>(body).Coordinates)!.Value;
                    var puddles = em.System<PuddleSystem>();
                    var reserve = em.GetComponent<PrivateReserveComponent>(body);
                    var request = new IntimacyRequest(active, IntimacyCommand.FinishOnFloor);
                    reserve.Units = 0;
                    sessions.Handle(player.Session, request);
                    Assert.That(puddles.TryGetPuddle(tile, out _), Is.False);
                    Assert.That(em.GetComponent<GenitalsComponent>(body).Arousal, Is.EqualTo(100));
                    reserve.Units = 4;
                    sessions.Handle(player.Session, request);
                    sessions.Handle(player.Session, request);
                    Assert.That(puddles.TryGetPuddle(tile, out var puddle), Is.True);
                    Assert.That(solutions.TryGetSolution(puddle, "puddle", out _, out var mix), Is.True);
                    Assert.That(mix.GetTotalPrototypeQuantity("WGCum").Int(), Is.EqualTo(4));
                    Assert.That(reserve.Units, Is.Zero);
                    Assert.That(em.GetComponent<GenitalsComponent>(body).Arousal, Is.EqualTo(50));
                    Assert.That(em.HasComponent<PrivateFluidComponent>(body), Is.False);
                    Assert.That(glass.Volume.Int(), Is.Zero);
                });
                await pair.RunTicksSync(5);
                await pair.Client.WaitAssertion(() =>
                {
                    var overlay = pair.Client.ResolveDependency<Robust.Client.Graphics.IOverlayManager>()
                        .GetOverlay<Content.Client._WG.Intimacy.InteractionOverlay>();
                    var pour = overlay.Cues.Single(c => c.Cue.Effect == InteractionEffect.Pour);
                    Assert.That(pour.Cue.Surface, Is.EqualTo(InteractionSurface.Floor));
                    Assert.That(pour.Cue.Bursts, Is.EqualTo(2));
                });
            }
            else
            {
                await server.WaitPost(() => glass.AddReagent("Water", glass.AvailableVolume));
                await Send(new IntimacyRequest(active, IntimacyCommand.FillVessel, vessel: vessel));
                await server.WaitAssertion(() =>
                {
                    Assert.That(em.GetComponent<GenitalsComponent>(body).Arousal, Is.EqualTo(100));
                    Assert.That(em.GetComponent<PrivateReserveComponent>(body).Units, Is.EqualTo(5));
                    Assert.That(em.HasComponent<PrivateFluidComponent>(body), Is.False);
                    glass.RemoveReagent("Water", 2);
                });
                await Send(new IntimacyRequest(active, IntimacyCommand.FillVessel, vessel: vessel));
                await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > active, "container transfer");
                await server.WaitAssertion(() =>
                {
                    Assert.That(glass.GetTotalPrototypeQuantity("WGCum").Int(), Is.EqualTo(2));
                    Assert.That(em.GetComponent<PrivateReserveComponent>(body).Units, Is.EqualTo(3));
                    Assert.That(em.GetComponent<GenitalsComponent>(body).Arousal, Is.EqualTo(50));
                    Assert.That(em.HasComponent<PrivateFluidComponent>(body), Is.False);
                    server.CfgMan.SetCVar(WolfgateCVars.IntimacyFluids, false);
                    Assert.That(glass.GetTotalPrototypeQuantity("WGCum").Int(), Is.Zero);
                    Assert.That(glass.GetTotalPrototypeQuantity("Water").Int(), Is.EqualTo(28));
                });
            }
        }
        finally
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyPhysiology, false);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyFluids, false);
                server.CfgMan.SetCVar(WolfgateCVars.ClimaxEnabled, false);
                server.CfgMan.SetCVar(WolfgateCVars.IntimacyEnabled, false);
            });
        }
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
            var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
            await pair.RunTicksSync(3);
            await pair.Client.WaitAssertion(() =>
            {
                Assert.That(Find<ContainerButton>(ui, "TabBoundaries").VisibleInTree, Is.True);
                Assert.That(Find<ContainerButton>(ui, "WGIntimateContact").Width, Is.GreaterThan(120));
                WGButtonTestInput.Click(Find<ContainerButton>(ui, "StarWGIntimateContact"));
            });
            await pair.RunTicksSync(2);
            await pair.Client.WaitAssertion(() => WGButtonTestInput.Click(Find<ContainerButton>(ui, "TabFavorites")));
            await pair.RunTicksSync(2);
            await pair.Client.WaitAssertion(() =>
            {
                var action = Find<ContainerButton>(ui, "WGIntimateContact");
                Assert.That(Descendants(ui.WindowRoot.Children.Single(c => c.Name == "PrivateInteraction"))
                    .Any(c => c.Name == "WGMassage"), Is.False);
                WGButtonTestInput.Click(action);
            });
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > initial, "the solo interaction");
            var active = panel.Revision;
            await pair.RunTicksSync(2);
            await pair.Client.WaitAssertion(() =>
            {
                Assert.That(Find<Button>(ui, "DecisionStop").VisibleInTree, Is.True);
                Assert.That(Find<Button>(ui, "EndSession").VisibleInTree, Is.True);
            });
            await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(
                new IntimacyRequest(active, IntimacyCommand.Climax)));
            await pair.RunTicksSync(5);
            await server.WaitAssertion(() => Assert.That(server.EntMan.GetComponent<GenitalsComponent>(player.Body).Arousal,
                Is.EqualTo(100), "Disabled climax must ignore a direct request."));
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(WolfgateCVars.ClimaxEnabled, true);
                server.EntMan.System<IntimacySystem>().Pleasure(player.Body)!.Adjust(10000);
            });
            await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(
                new IntimacyRequest(initial, IntimacyCommand.Climax)));
            await pair.RunTicksSync(5);
            Assert.That(panel.Revision, Is.EqualTo(active), "The old request must not finish the new action.");
            await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(
                new IntimacyRequest(active, IntimacyCommand.Climax)));
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > active, "climax");
            await server.WaitAssertion(() => Assert.That(server.EntMan.GetComponent<GenitalsComponent>(player.Body).Arousal,
                Is.EqualTo(50)));
            await pair.RunTicksSync(3);
            await pair.Client.WaitAssertion(() => WGButtonTestInput.Click(Find<ContainerButton>(ui, "TabRecent")));
            await pair.RunTicksSync(2);
            await pair.Client.WaitAssertion(() =>
                Assert.That(Find<ContainerButton>(ui, "WGIntimateContact").VisibleInTree, Is.True));
            await pair.Client.WaitAssertion(() => WGButtonTestInput.Click(Find<ContainerButton>(ui, "TabBoundaries")));
            await pair.RunTicksSync(2);
            var idle = panel.Revision;
            await pair.Client.WaitAssertion(() => WGButtonTestInput.Click(Find<CheckBox>(ui, "AllowInternal")));
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.Revision > idle, "save boundary");
            await pair.Client.WaitAssertion(() => WGButtonTestInput.Click(Find<Button>(ui, "EndSession")));
            await pair.RunTicksSync(6);
            await server.WaitPost(() =>
            {
                var open = verbs.GetLocalVerbs(player.Body, player.Body, typeof(InteractionVerb))
                    .Single(v => v.Text == loc.GetString("wg-intimacy-self"));
                verbs.ExecuteVerb(open, player.Body, player.Body);
            });
            await GenitalConsentTestHelpers.WaitFor(pair, () => panel.IsOpen, "reopen settings");
            await pair.RunTicksSync(3);
            await pair.Client.WaitAssertion(() => WGButtonTestInput.Click(Find<ContainerButton>(ui, "TabFavorites")));
            await pair.RunTicksSync(2);
            await pair.Client.WaitAssertion(() =>
            {
                Assert.That(Find<ContainerButton>(ui, "WGIntimateContact").VisibleInTree, Is.True);
                WGButtonTestInput.Click(Find<ContainerButton>(ui, "TabBoundaries"));
            });
            await pair.RunTicksSync(2);
            await pair.Client.WaitAssertion(() =>
            {
                Assert.That(Find<CheckBox>(ui, "AllowInternal").Pressed, Is.False);
                pair.Client.CfgMan.SetCVar(InteractionPreferences.BlockedGroups, 0);
                pair.Client.CfgMan.SetCVar(InteractionPreferences.Favorites, string.Empty);
            });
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

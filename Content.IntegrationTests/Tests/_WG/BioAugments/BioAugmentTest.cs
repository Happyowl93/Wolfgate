#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using Content.Shared._Goobstation.Autosurgeon;
using Content.Shared._WG.Augments;
using Content.Shared._Onyx.Wounds;
using Content.Shared._WG.Wolfmed.Compat;
using Content.Shared.Body.Part;
using Content.Shared.Movement.Components;
using Content.Server.Power.Components;
using Content.Server._WG.Wolfmed.Life;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Kitchen;
using Robust.Shared.Containers;
using Content.Client.Lobby;
using Content.Server._WG.Augments;
using Content.Server.Database;
using Content.Server.Preferences.Managers;
using Content.Server._WG.Xenonids.Spoils;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Body.Systems;
using Content.Shared.Preferences;
using Robust.Client.State;
using Robust.Shared.Network;
using System.Threading.Tasks;
using Content.Server._WG.BioAugments;
using Content.Shared._WG.BioAugments;
using Content.Shared._White.Overlays;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Overlays;
using Content.Shared._Goobstation.Flashbang;
using Content.Server.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._WG.BioAugments;

/// <summary>Exercise genetic adaptations, physical payment, dormancy and saved depletion clock.</summary>
[TestFixture]
[TestOf(typeof(WGBioAugmentSystem))]
public sealed class BioAugmentTest
{
    [Test]
    public async Task MetabolismAndFieldRefills()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var bio = server.System<WGBioAugmentSystem>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            const string eyes = "WGNictitatingMembrane";
            var state = new WGBioReserve { Fuel = WGBioReserve.Capacity };
            foreach (var implant in proto.EnumeratePrototypes<WGBioAugmentPrototype>())
            {
                Assert.That(implant.Costs, Has.Length.EqualTo(3));
                Assert.That(implant.Upkeep, Has.Length.EqualTo(3));
                state.Stages[implant.ID] = 1;
            }

            var movement = entities.GetComponent<MovementSpeedModifierComponent>(mob);
            var baseline = movement.CurrentSprintSpeed;
            bio.Restore(mob, state.Pack());
            var host = entities.GetComponent<WGBioHostComponent>(mob);
            Assert.That(bio.Capture(mob), Is.EqualTo(state.Pack()));
            bio.Metabolize(mob, host);
            Assert.That(host.Reserve.Fuel, Is.EqualTo(WGBioReserve.Capacity - 25 * WGBioReserve.TickUnits));

            state.Stages["WGHyperplasticMusculature"] = 3;
            state.Stages[eyes] = 2;
            bio.Restore(mob, state.Pack());
            Assert.That(entities.HasComponent<NightVisionComponent>(mob), Is.True);
            Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(baseline * 1.15f).Within(0.001f));
            state.Stages[eyes] = 3;
            bio.Restore(mob, state.Pack());
            Assert.That(entities.HasComponent<ThermalVisionComponent>(mob), Is.True);
            var solutions = server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(mob, "chemicals", out var stream, out _), Is.True);
            state.Fuel = 0;
            bio.Restore(mob, state.Pack());
            Assert.That(host.Reserve.Fuel, Is.Zero);
            var crate = entities.SpawnEntity("WGCrateBioSuppressant", map.GridCoords);
            var doses = entities.EntityQuery<WGBioSuppressantComponent>().ToArray();
            Assert.That(doses, Has.Length.EqualTo(5));
            var use = new UseInHandEvent(mob);
            entities.EventBus.RaiseLocalEvent(doses[0].Owner, use);
            Assert.That(use.Handled, Is.True);
            Assert.That(entities.IsQueuedForDeletion(doses[0].Owner), Is.True);
            var repeat = new UseInHandEvent(mob);
            entities.EventBus.RaiseLocalEvent(doses[1].Owner, repeat);
            Assert.That(repeat.Handled, Is.False);
            Assert.That(entities.IsQueuedForDeletion(doses[1].Owner), Is.False);
            Assert.That(entities.HasComponent<ThermalVisionComponent>(mob), Is.False);
            Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(baseline).Within(0.001f));
            for (var i = 0; i < 30; i++)
                bio.Metabolize(mob, host);
            Assert.That(host.Reserve.EmptyTicks, Is.Zero);
            for (var i = 0; i < 4; i++)
                bio.Metabolize(mob, host);
            var saved = WGBioReserve.Read(bio.Capture(mob), proto);
            Assert.That(saved.EmptyTicks, Is.EqualTo(4));
            Assert.That(saved.Strength(eyes), Is.Zero);
            Assert.That(solutions.TryAddReagent(stream!.Value, "WGBlackGoo", 150), Is.True);
            Assert.That(host.Reserve.Fuel, Is.EqualTo(WGBioReserve.Capacity));
            Assert.That(host.Reserve.EmptyTicks, Is.Zero);
            entities.DeleteEntity(crate);
            entities.DeleteEntity(mob);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StoredGooIsIndependentOfBloodChemistry()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var bio = server.System<WGBioAugmentSystem>();
        var chemistry = server.System<SharedSolutionContainerSystem>();
        var blood = server.System<BloodstreamSystem>();
        var proto = server.ResolveDependency<IPrototypeManager>();
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            bio.Restore(mob, "Bio:1200:0:0:0:WGChitinousDermis=1");
            var host = entities.GetComponent<WGBioHostComponent>(mob);
            var state = host.Reserve;
            Assert.That(chemistry.TryGetSolution(mob, "chemicals", out var stream, out var solution), Is.True);
            const string goo = "WGBlackGoo";
            Assert.That(solution!.GetTotalPrototypeQuantity(goo), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(state.Fuel, Is.EqualTo(10 * WGBioReserve.Units));
            Assert.That(blood.TryModifyBloodLevel(mob, -10), Is.True);
            Assert.That(state.Fuel, Is.EqualTo(9 * WGBioReserve.Units));
            Assert.That(blood.TryModifyBloodLevel(mob, 10), Is.True);
            Assert.That(state.Fuel, Is.EqualTo(9 * WGBioReserve.Units));

            // Draw blood and sample the medicine solution as a syringe does, then purge the rest.
            Assert.That(chemistry.TryGetSolution(mob, "bloodstream", out var bloodVolume, out _), Is.True);
            chemistry.TryAddReagent(stream!.Value, "Water", 9);
            var draw = chemistry.SplitSolution(bloodVolume!.Value, 5);
            var sample = chemistry.SplitSolution(stream.Value, 1);
            Assert.That(draw.GetTotalPrototypeQuantity(goo), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(sample.GetTotalPrototypeQuantity(goo), Is.EqualTo(FixedPoint2.Zero));
            chemistry.RemoveAllSolution(stream.Value);
            Assert.That(state.Fuel, Is.EqualTo(9 * WGBioReserve.Units));

            Assert.That(blood.TryAddToChemicals(mob, new Solution(goo, FixedPoint2.New(2.37f))), Is.True);
            Assert.That(solution.GetTotalPrototypeQuantity(goo), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(state.Fuel, Is.EqualTo(1137 * WGBioReserve.Hundredth));
            for (var i = 0; i < 120; i++)
                bio.Metabolize(mob, host);
            Assert.That(state.Fuel, Is.EqualTo(637 * WGBioReserve.Hundredth));
            Assert.That(WGBioReserve.Read(bio.Capture(mob), proto).Fuel, Is.EqualTo(state.Fuel));
            Assert.That(entities.GetComponent<WGBioStatusComponent>(mob).State, Is.EqualTo(bio.Capture(mob)));

            Assert.That(chemistry.TryAddReagent(stream.Value, goo, 160), Is.True);
            Assert.That(state.Fuel, Is.EqualTo(WGBioReserve.Capacity));
            chemistry.TryAddReagent(stream.Value, goo, FixedPoint2.Epsilon,
                data: new List<ReagentData> { new DnaData { DNA = "donor" } });
            Assert.That(solution.GetTotalPrototypeQuantity(goo), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(state.Fuel, Is.EqualTo(WGBioReserve.Capacity));
            Assert.That(entities.HasComponent<WGBioExposureComponent>(mob), Is.False);
            var other = entities.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(blood.TryAddToChemicals(other, new Solution("WGBlackGoo", 2)), Is.True);
            Assert.That(entities.HasComponent<WGBioExposureComponent>(other), Is.True);
            Assert.That(bio.Capture(other), Is.Empty);
            Assert.That(chemistry.TryGetSolution(other, "chemicals", out var otherStream, out _), Is.True);
            var flash = new FlashDurationMultiplierEvent();
            entities.EventBus.RaiseLocalEvent(other, flash);
            Assert.That(flash.Multiplier, Is.EqualTo(1.5f));
            entities.GetComponent<WGBioExposureComponent>(other).NextTick = TimeSpan.Zero;
            bio.Update(0f);
            Assert.That(otherStream!.Value.Comp.Solution.GetTotalPrototypeQuantity("WGBlackGoo"), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(entities.HasComponent<WGBioExposureComponent>(other), Is.False);
            entities.DeleteEntity(other);
            entities.DeleteEntity(mob);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BleedingCostsActualVolumeEvenDuringSuppression()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var bio = server.System<WGBioAugmentSystem>();
        var blood = server.System<BloodstreamSystem>();
        var solutions = server.System<SharedSolutionContainerSystem>();
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            bio.Restore(mob, "Bio:1200:0:30:0:WGChitinousDermis=1");
            var state = entities.GetComponent<WGBioHostComponent>(mob).Reserve;
            Assert.That(blood.TryAddToChemicals(mob, new Solution("Water", 10)), Is.True);
            for (var i = 0; i < 10; i++)
                Assert.That(blood.TryModifyBloodLevel(mob, -FixedPoint2.Epsilon), Is.True);
            Assert.That(state.Fuel, Is.EqualTo(999 * WGBioReserve.Hundredth));
            Assert.That(blood.TryModifyBloodLevel(mob, -10), Is.True);
            Assert.That(state.Fuel, Is.EqualTo(899 * WGBioReserve.Hundredth));
            Assert.That(state.DormantTicks, Is.EqualTo(30));
            Assert.That(entities.GetComponent<WGBioStatusComponent>(mob).State, Is.EqualTo(bio.Capture(mob)));

            Assert.That(solutions.TryGetSolution(mob, "bloodstream", out var stream, out var contents), Is.True);
            solutions.SplitSolution(stream!.Value, contents!.Volume - 5);
            Assert.That(blood.TryModifyBloodLevel(mob, -50), Is.True);
            Assert.That(state.Fuel, Is.EqualTo(849 * WGBioReserve.Hundredth));
            Assert.That(blood.TryModifyBloodLevel(mob, -50), Is.True);
            Assert.That(state.Fuel, Is.EqualTo(849 * WGBioReserve.Hundredth));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PaidInstallationAndCreatorSave()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true });
        var server = pair.Server;
        var entities = server.EntMan;
        var bio = server.System<WGBioAugmentSystem>();
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        var map = await pair.CreateTestMap();
        var client = pair.Client;
        var states = client.ResolveDependency<IStateManager>();
        await pair.RunTicksSync(1);
        await PoolManager.WaitUntil(client, () => states.CurrentState is LobbyState, 600);
        var user = client.ResolveDependency<IClientNetManager>().ServerChannel!.UserId;
        var initial = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBankBalance(30000);
        const int slot = 0;
        HumanoidCharacterProfile Stored() => (HumanoidCharacterProfile) prefs.GetPreferences(user).Characters[slot];

        async Task Persist(Func<Task?> operation)
        {
            Task? task = null;
            await server.WaitPost(() => task = operation());
            Assert.That(task, Is.Not.Null);
            await PoolManager.WaitUntil(server, () => task!.IsCompleted, 300);
            Assert.That(task!.IsCompletedSuccessfully, Is.True);
        }

        await Persist(() => prefs.SetProfile(user, slot, initial.WithBioAugments("", 500)));
        const string heart = "WGSecondaryHeart";
        var arm = new Dictionary<WGAugmentPlace, WGAugmentChoice>
        {
            [WGAugmentSlot.LeftArm] = new("WGAugmentCyberLeftArm", "WGAugmentStyleCyborg"),
        };
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithAugments(arm), false));
        Assert.That(Stored().Augments.Count, Is.EqualTo(1));
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioOrder(new() { [heart] = 1 }, 0), false));
        Assert.That(Stored().BioAugments, Is.Empty);
        Assert.That(Stored().BankedGoo, Is.EqualTo(150));
        Assert.That(Stored().BankBalance, Is.EqualTo(30000));
        Assert.That(Stored().Augments.Count, Is.EqualTo(1));
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithAugments(new Dictionary<WGAugmentPlace, WGAugmentChoice>()), false));
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioOrder(new() { [heart] = 1 }, 149), false));
        Assert.That(Stored().BioAugments, Is.Empty, "Installation and refill together exceed the bank cap.");
        Assert.That(Stored().BankedGoo, Is.EqualTo(150));
        Assert.That(Stored().BankBalance, Is.EqualTo(30000));
        var install = Stored().WithBioOrder(new() { [heart] = 1 }, 89);
        await Persist(() => prefs.SetProfile(user, slot, install, authoritative: false));
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithAugments(arm), false));
        Assert.That(Stored().Augments, Is.Empty);
        Assert.That(Stored().BankBalance, Is.EqualTo(5000));
        Assert.That(Stored().BankedGoo, Is.EqualTo(31));
        Assert.That(Stored().BioAugments, Is.EqualTo("Bio:10800:0:0:0:WGSecondaryHeart=1"));
        await Persist(() => prefs.SetProfile(user, slot, install, authoritative: false));
        Assert.That(Stored().BankedGoo, Is.EqualTo(31), "A stale order must not charge twice.");
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioOrder(new() { ["WGChitinousDermis"] = 1 }, 0), false));
        Assert.That(Stored().BankedGoo, Is.EqualTo(31), "The character cannot afford another installation.");

        // Replenish the bank between saves to cover the two upgrades separately.
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioAugments(Stored().BioAugments, 150)));
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioOrder(new() { [heart] = 3 }, 0), false));
        Assert.That(Stored().BankedGoo, Is.EqualTo(150), "Two upgrades cost more than a full bank.");
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioOrder(new() { [heart] = 2 }, 60), false));
        Assert.That(Stored().BankedGoo, Is.EqualTo(15));
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioOrder(new(), 1), false));
        Assert.That(Stored().BankedGoo, Is.EqualTo(15), "The reserve is full.");
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioAugments(Stored().BioAugments, 150)));
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioOrder(new() { [heart] = 3 }, 0), false));
        Assert.That(Stored().BankedGoo, Is.Zero);
        Assert.That(Stored().BioOrder, Is.Empty);

        EntityUid mob = default;
        var hardware = server.System<WGAugmentSystem>();
        await server.WaitAssertion(() =>
        {
            mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, mob);
            var before = new ModifyPainGainEvent(1f);
            entities.EventBus.RaiseLocalEvent(mob, ref before);
            hardware.OnSpawned(mob, user, Stored(), new WGAugmentSpawnSlot(slot, EntityUid.Invalid));
            var pain = new ModifyPainGainEvent(1f);
            entities.EventBus.RaiseLocalEvent(mob, ref pain);
            Assert.That(pain.Multiplier, Is.EqualTo(before.Multiplier * 0.76f).Within(0.001f));
            bio.Metabolize(mob, entities.GetComponent<WGBioHostComponent>(mob));
        });
        var played = new WGAugmentSystem.PlayedCharacter(slot, EntityUid.Invalid, mob, new(), new());
        await Persist(() => hardware.SaveBody(user, played, mob));
        var stored = Stored().BioAugments;
        Assert.That(stored, Is.EqualTo("Bio:17960:0:0:0:WGSecondaryHeart=3"));
        await Persist(() => prefs.SetProfile(user, slot, initial.WithBioAugments("Bio:18000:0:0:0:WGSecondaryHeart=3", 99999),
            authoritative: false));
        Assert.That(Stored().BioAugments, Is.EqualTo(stored));
        Assert.That(Stored().BankedGoo, Is.Zero);
        await server.WaitAssertion(() =>
        {
            var solutions = server.System<SharedSolutionContainerSystem>();
            var atm = entities.SpawnEntity("ComputerBankATM", map.GridCoords);
            entities.GetComponent<ApcPowerReceiverComponent>(atm).Powered = true;
            var beaker = entities.SpawnEntity("BluespaceBeaker", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(mob, beaker), Is.True);
            Assert.That(solutions.TryGetDrainableSolution(beaker, out var container, out var liquid), Is.True);
            solutions.TryAddReagent(container!.Value, "WGBlackGoo", FixedPoint2.New(2.5f));
            solutions.TryAddReagent(container.Value, "Water", 1);
            void Deposit() => entities.EventBus.RaiseLocalEvent(beaker,
                new BeforeRangedInteractEvent(mob, beaker, atm, map.GridCoords, true));
            Deposit();
            Assert.That(Stored().BankedGoo, Is.Zero, "Mixed solutions must stay in the beaker.");
            Assert.That(liquid!.Volume, Is.EqualTo(FixedPoint2.New(3.5f)));
            solutions.RemoveReagent(container.Value, "Water", 1);
            Deposit();
            Deposit();
            Assert.That(liquid.Volume, Is.EqualTo(FixedPoint2.New(0.5f)));
            Assert.That(Stored().BankedGoo, Is.EqualTo(2));
            Assert.That(solutions.TryAddReagent(container.Value, "WGBlackGoo", 160), Is.True);
            Deposit();
            Assert.That(Stored().BankedGoo, Is.EqualTo(150));
            Assert.That(liquid.Volume, Is.EqualTo(FixedPoint2.New(12.5f)));
            Deposit();
            Assert.That(Stored().BankedGoo, Is.EqualTo(150));
            Assert.That(liquid.Volume, Is.EqualTo(FixedPoint2.New(12.5f)), "A full bank must leave the beaker untouched.");
        });
        await Persist(() => prefs.SetProfile(user, slot, Stored().WithBioOrder(new(), 1), false));
        Assert.That(Stored().BioAugments, Is.EqualTo(stored), "An active character must use a physical dose.");
        await Persist(() => hardware.Forfeit(user, played, "wg-augments-forfeit"));
        await server.WaitAssertion(() =>
        {
            Assert.That(Stored().BioAugments, Is.Empty);
            Assert.That(Stored().BankedGoo, Is.EqualTo(150));
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
            entities.DeleteEntity(mob);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GeneticsSurviveOrganLossAndRejectCyberware()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var bio = server.System<WGBioAugmentSystem>();
        var db = server.ResolveDependency<IServerDbManager>();
        var map = await pair.CreateTestMap();
        var user = new NetUserId(Guid.NewGuid());
        const string saved = "Bio:345:0:15:8:WGChitinousDermis=2,WGNictitatingMembrane=3";
        await db.InitPrefsAsync(user, HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBioAugments(saved, 425), default);
        var loaded = (HumanoidCharacterProfile) (await db.GetPlayerPreferencesAsync(user, default))!.Characters[0];
        Assert.That(loaded.BioAugments, Is.EqualTo(saved));
        Assert.That(loaded.BankedGoo, Is.EqualTo(150));
        await server.WaitAssertion(() =>
        {
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            bio.Restore(mob, loaded.BioAugments);
            Assert.That(bio.Capture(mob), Is.EqualTo(saved));
            var body = server.System<SharedBodySystem>();
            var eyes = body.GetBodyOrgans(mob).Single(o => o.Component.SlotId == "eyes");
            body.RemoveOrgan(eyes.Id);
            Assert.That(bio.Capture(mob), Is.EqualTo(saved));
            var host = entities.GetComponent<WGBioHostComponent>(mob);
            host.Reserve.DormantTicks = 0;
            bio.Metabolize(mob, host);
            Assert.That(host.Reserve.Fuel, Is.EqualTo((345 - 15 - 40) * WGBioReserve.TickUnits));
            Assert.That(entities.HasComponent<ThermalVisionComponent>(mob), Is.True);
            var head = body.GetBodyChildrenOfType(mob, BodyPartType.Head).Single().Id;
            var cyberEyes = entities.SpawnEntity("BasicCyberneticEyes", map.GridCoords);
            Assert.That(body.InsertOrgan(head, cyberEyes, "eyes"), Is.False);
            Assert.That(body.InsertOrgan(head, eyes.Id, "eyes"), Is.True);
            var device = entities.SpawnEntity("WGAutosurgeonPainEditor", map.GridCoords);
            var surgeon = entities.GetComponent<AutoSurgeonComponent>(device);
            var surgery = server.System<AutoSurgeonSystem>();
            Assert.That(surgery.WgRefusesHost((device, surgeon), mob, mob), Is.True);
            Assert.That(surgery.WgApplyUpgrade(mob, surgeon), Is.False);
            entities.DeleteEntity(device);
            entities.DeleteEntity(cyberEyes);
            entities.DeleteEntity(mob);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AmputationPreservesGenesAndRejectsAnUpgradedGraft()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var bio = server.System<WGBioAugmentSystem>();
        var body = server.System<SharedBodySystem>();
        var detach = server.System<WolfmedBodySystem>();
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            var donor = entities.SpawnEntity("MobHuman", map.GridCoords);
            const string dna = "Bio:345:0:0:0:WGHyperplasticMusculature=3";
            bio.Restore(mob, dna);
            EntityUid Left(EntityUid uid, BodyPartType type) =>
                body.GetBodyChildrenOfType(uid, type, symmetry: BodyPartSymmetry.Left).Single().Id;
            var arm = Left(mob, BodyPartType.Arm);
            var (torso, slot) = body.GetParentPartAndSlotOrNull(arm)!.Value;
            Assert.That(detach.TryDetachPart(arm), Is.True);
            Assert.That(bio.Capture(mob), Is.EqualTo(dna));
            Assert.That(bio.Capture(arm), Is.Empty);
            Assert.That(entities.GetComponent<WGBioStatusComponent>(mob).Muscle, Is.EqualTo(3));

            var graft = Left(donor, BodyPartType.Arm);
            var hand = Left(donor, BodyPartType.Hand);
            var handSlot = body.GetParentPartAndSlotOrNull(hand)!.Value.Slot;
            Assert.That(detach.TryDetachPart(hand), Is.True);
            // Amputation drops the hand separately. Assemble the graft after detaching it.
            Assert.That(detach.TryDetachPart(graft), Is.True);
            var cyberHand = entities.SpawnEntity("DexLeftHand", map.GridCoords);
            Assert.That(body.AttachPart(graft, handSlot, cyberHand), Is.True);
            Assert.That(body.GetBodyPartChildren(graft).Any(part => part.Id == cyberHand), Is.True);
            Assert.That(body.AttachPart(torso, slot, graft), Is.False);
            Assert.That(body.AttachPart(torso, slot, arm), Is.True);
            Assert.That(bio.Capture(mob), Is.EqualTo(dna));
            entities.DeleteEntity(graft);
            entities.DeleteEntity(hand);
            entities.DeleteEntity(donor);
            entities.DeleteEntity(mob);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RoyalJellyExtendsBlackGooOutsideTheBody()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var solutions = server.System<SharedSolutionContainerSystem>();
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            const string goo = "WGBlackGoo";
            const string jelly = "WGXenoRoyalJelly";
            var jar = entities.SpawnEntity("WGXenoRoyalJellyJar", map.GridCoords);
            var vial = entities.SpawnEntity("BaseChemistryEmptyVial", map.GridCoords);
            Assert.That(solutions.TryGetDrainableSolution(jar, out var source, out var contents), Is.True);
            Assert.That(contents!.GetTotalPrototypeQuantity(jelly), Is.EqualTo(FixedPoint2.New(10)));
            Assert.That(solutions.TryGetDrainableSolution(vial, out var batch, out var liquid), Is.True);
            Assert.That(solutions.TryAddReagent(batch!.Value, goo, 15), Is.True);
            Assert.That(solutions.TryAddSolution(batch.Value, solutions.SplitSolution(source!.Value, 10)), Is.True);
            Assert.That(liquid!.GetTotalPrototypeQuantity(goo), Is.EqualTo(FixedPoint2.New(25)));
            Assert.That(liquid.Volume, Is.EqualTo(FixedPoint2.New(25)));
            Assert.That(liquid.GetPurity(goo), Is.GreaterThanOrEqualTo(Solution.StandardPurityThreshold));

            solutions.RemoveAllSolution(batch.Value);
            Assert.That(solutions.TryAddReagent(batch.Value, jelly, 10), Is.True);
            Assert.That(liquid.GetTotalPrototypeQuantity(goo), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(solutions.TryAddReagent(batch.Value, goo, FixedPoint2.New(0.5f)), Is.True);
            Assert.That(liquid.GetTotalPrototypeQuantity(goo), Is.EqualTo(FixedPoint2.New(10.5f)));
            Assert.That(liquid.GetTotalPrototypeQuantity(jelly), Is.EqualTo(FixedPoint2.Zero));

            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            server.System<WGBioAugmentSystem>().Restore(mob, "Bio:1200:0:0:0:WGChitinousDermis=1");
            Assert.That(server.System<BloodstreamSystem>().TryAddToChemicals(mob, new Solution(jelly, 5)), Is.True);
            Assert.That(solutions.TryGetSolution(mob, "chemicals", out _, out var blood), Is.True);
            Assert.That(blood!.GetTotalPrototypeQuantity(goo), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(entities.GetComponent<WGBioHostComponent>(mob).Reserve.Fuel, Is.EqualTo(10 * WGBioReserve.Units));
            Assert.That(blood.GetTotalPrototypeQuantity(jelly), Is.EqualTo(FixedPoint2.New(5)));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GrindXenonidSpecimens()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var containers = server.System<SharedContainerSystem>();
        var solutions = server.System<SharedSolutionContainerSystem>();
        var map = await pair.CreateTestMap();
        var batches = new List<(EntityUid Grinder, EntityUid Specimen, EntityUid Output, int Yield)>();
        await server.WaitAssertion(() =>
        {
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            var xeno = entities.SpawnEntity("CMXenoWarrior", map.GridCoords);
            server.System<MobStateSystem>().ChangeMobState(xeno, MobState.Dead);
            var spoils = entities.GetComponent<WGXenoSpoilsComponent>(xeno);
            var system = server.System<WGXenoSpoilsSystem>();
            Assert.That(system.Dissect((xeno, spoils)), Is.Not.Null);
            Assert.That(system.Dissect((xeno, spoils)), Is.Null);

            void Grind(EntityUid specimen, string vessel, int expected)
            {
                var grinder = entities.SpawnEntity("KitchenReagentGrinder", map.GridCoords);
                var output = entities.SpawnEntity(vessel, map.GridCoords);
                var slot = containers.GetContainer(grinder, SharedReagentGrinder.BeakerSlotId);
                Assert.That(containers.Insert(output, slot), Is.True);
                var insert = new InteractUsingEvent(mob, specimen, grinder, map.GridCoords);
                entities.EventBus.RaiseLocalEvent(grinder, insert);
                Assert.That(insert.Handled, Is.True);
                entities.GetComponent<ApcPowerReceiverComponent>(grinder).Powered = true;
                var start = new ReagentGrinderStartMessage(GrinderProgram.Grind);
                entities.EventBus.RaiseLocalEvent(grinder, start);
                batches.Add((grinder, specimen, output, expected));
            }

            Grind(entities.EntityQuery<WGXenoSampleComponent>().Single().Owner, "BaseChemistryEmptyVial", 15);
            Grind(entities.SpawnEntity("WGXenoPlasmaSample", map.GridCoords), "Beaker", 40);
            Grind(entities.SpawnEntity("WGXenoHeartSpecimenT1", map.GridCoords), "BaseChemistryEmptyVial", 15);
            Grind(entities.SpawnEntity("WGXenoHeartSpecimenT2", map.GridCoords), "Beaker", 35);
            Grind(entities.SpawnEntity("WGXenoHeartSpecimenT3", map.GridCoords), "LargeBeaker", 75);
            Grind(entities.SpawnEntity("WGXenoHeartSpecimenTQ", map.GridCoords), "BluespaceBeaker", 200);
            Grind(entities.SpawnEntity("WGXenoHeartBloodQueen", map.GridCoords), "BluespaceBeaker", 350);
            Grind(entities.SpawnEntity("WGXenoHeartSpecimenT3", map.GridCoords), "Beaker", 0);
        });
        await pair.RunTicksSync(320);
        await server.WaitAssertion(() =>
        {
            foreach (var (grinder, specimen, output, expected) in batches)
            {
                Assert.That(solutions.TryGetDrainableSolution(output, out _, out var liquid), Is.True);
                Assert.That(liquid!.GetTotalPrototypeQuantity("WGBlackGoo"), Is.EqualTo(FixedPoint2.New(expected)));
                Assert.That(entities.Deleted(specimen), Is.EqualTo(expected > 0));
                entities.DeleteEntity(grinder);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RejectionAfterDepletion()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var bio = server.System<WGBioAugmentSystem>();
        var life = server.System<WolfmedLifeSystem>();
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var mob = entities.SpawnEntity("MobHuman", map.GridCoords);
            bio.Restore(mob, "Bio:0:9:0:0:WGChitinousDermis=1");
            var host = entities.GetComponent<WGBioHostComponent>(mob);
            bio.Metabolize(mob, host);
            Assert.That(entities.GetComponent<WGBioStatusComponent>(mob).Weak, Is.True);
            host.Reserve.EmptyTicks = 29;
            bio.Metabolize(mob, host);
            Assert.That(life.InArrest(mob), Is.True);
            Assert.That(server.System<BloodstreamSystem>().TryAddToChemicals(mob, new Solution("WGBlackGoo", 5)), Is.True);
            Assert.That(entities.GetComponent<WGBioStatusComponent>(mob).Weak, Is.False);
            Assert.That(life.InArrest(mob), Is.True, "Refilling should not reverse existing cardiac arrest.");
            entities.DeleteEntity(mob);
        });
        await pair.CleanReturnAsync();
    }
}

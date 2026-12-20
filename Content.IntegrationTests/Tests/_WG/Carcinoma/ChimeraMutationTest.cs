#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.Client.Lobby;
using Content.Server._WG.Augments;
using Content.Server._WG.BioAugments;
using Content.Server.Database;
using Content.Server.Power.Components;
using Content.Server.Preferences.Managers;
using Content.Shared._WG.BioAugments;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Kitchen;
using Content.Shared.Preferences;
using Robust.Client.State;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._WG.Carcinoma;

/// <summary>Exercise Chimera resource transfers, mixed purchases and live genetic effects.</summary>
[TestFixture]
public sealed class ChimeraMutationTest
{
    private const string Mantle = "WGChimeraMantle";
    private const string Marrow = "WGChimeraMarrow";
    private const string Carapace = "WGChimeraCarapace";

    /// <summary>Grinding consumes a nucleus. The ATM rejects mixtures and credits only pure whole units.</summary>
    [Test]
    public async Task GrindAndDeposit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        var user = pair.Player!.UserId;
        var map = await pair.CreateTestMap();
        var containers = server.System<SharedContainerSystem>();
        var solutions = server.System<SharedSolutionContainerSystem>();
        var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBioAugments("", 15, 990, 0);
        Task save = default!;
        await server.WaitPost(() => save = prefs.SetProfile(user, 0, profile));
        await save;
        EntityUid nucleus = default, vial = default, mob = default;
        await server.WaitAssertion(() =>
        {
            mob = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player, mob);
            server.System<WGAugmentSystem>().Track(user, new WGAugmentSystem.PlayedCharacter(0, EntityUid.Invalid, mob, new(), new()));
            var grinder = em.SpawnAttachedTo("KitchenReagentGrinder", map.GridCoords);
            vial = em.SpawnAttachedTo("BaseChemistryEmptyVial", map.GridCoords);
            nucleus = em.SpawnAttachedTo("WGAvatarNucleus", map.GridCoords);
            Assert.That(containers.Insert(vial, containers.GetContainer(grinder, SharedReagentGrinder.BeakerSlotId)));
            var insert = new InteractUsingEvent(mob, nucleus, grinder, map.GridCoords);
            em.EventBus.RaiseLocalEvent(grinder, insert);
            Assert.That(insert.Handled);
            em.GetComponent<ApcPowerReceiverComponent>(grinder).Powered = true;
            em.EventBus.RaiseLocalEvent(grinder, new ReagentGrinderStartMessage(GrinderProgram.Grind));
        });
        await pair.RunTicksSync(320);
        await server.WaitAssertion(() =>
        {
            HumanoidCharacterProfile Stored() => (HumanoidCharacterProfile) prefs.GetPreferences(user).Characters[0];
            Assert.That(em.Deleted(nucleus));
            Assert.That(solutions.TryGetDrainableSolution(vial, out var source, out var liquid));
            Assert.That(liquid!.GetTotalPrototypeQuantity("WGAvatarExtract"), Is.EqualTo(FixedPoint2.New(1)));
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(mob, vial));
            var atm = em.SpawnAttachedTo("ComputerBankATM", map.GridCoords);
            em.GetComponent<ApcPowerReceiverComponent>(atm).Powered = true;
            void Deposit() => em.EventBus.RaiseLocalEvent(vial,
                new BeforeRangedInteractEvent(mob, vial, atm, map.GridCoords, true));
            solutions.TryAddReagent(source!.Value, "WGProgenitorIchor", 1);
            Deposit();
            Assert.That(Stored().BankedExtract, Is.Zero);
            Assert.That(liquid.Volume, Is.EqualTo(FixedPoint2.New(2)));
            solutions.RemoveReagent(source.Value, "WGProgenitorIchor", 1);
            Deposit();
            Deposit();
            Assert.That(Stored().BankedExtract, Is.EqualTo(1));
            Assert.That(liquid.Volume, Is.EqualTo(FixedPoint2.Zero));
            Assert.That(solutions.TryAddReagent(source.Value, "WGProgenitorIchor", 12.5f));
            Deposit();
            Assert.That(Stored().BankedIchor, Is.EqualTo(1000));
            Assert.That(liquid.Volume, Is.EqualTo(FixedPoint2.New(2.5f)));
            Assert.That(Stored().BankedGoo, Is.EqualTo(15));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Saved funds come from the server. A mixed order either settles in full or spends nothing.</summary>
    [Test]
    public async Task MixedOrder()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true });
        var server = pair.Server;
        var client = pair.Client;
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        var states = client.ResolveDependency<IStateManager>();
        await pair.RunTicksSync(1);
        await PoolManager.WaitUntil(client, () => states.CurrentState is LobbyState, 600);
        var user = client.ResolveDependency<IClientNetManager>().ServerChannel!.UserId;
        HumanoidCharacterProfile Stored() => (HumanoidCharacterProfile) prefs.GetPreferences(user).Characters[0];

        async Task Save(HumanoidCharacterProfile profile, bool authoritative = false)
        {
            Task write = default!;
            await server.WaitPost(() => write = prefs.SetProfile(user, 0, profile, authoritative));
            await PoolManager.WaitUntil(server, () => write.IsCompleted, 300);
            await write;
            await pair.RunTicksSync(3);
        }

        var initial = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBankBalance(100000)
            .WithBioAugments("", 60, 800, 0);
        await Save(initial, true);
        var order = new Dictionary<string, int> { ["WGSecondaryHeart"] = 1, [Mantle] = 3, [Carapace] = 1 };
        await Save(Stored().WithBioOrder(order));
        Assert.That(Stored().BioAugments, Is.Empty);
        Assert.That(Stored().BankBalance, Is.EqualTo(100000));
        Assert.That(Stored().BankedIchor, Is.EqualTo(800));
        Assert.That(Stored().BankedGoo, Is.EqualTo(60));
        await Save(Stored().WithBioAugments("", extract: 1).WithBioOrder(order));
        Assert.That(Stored().BankedExtract, Is.Zero, "A creator save cannot invent an extract dose.");
        await Save(Stored().WithBioAugments("", extract: 1), true);
        var pending = Stored().WithBioOrder(order);
        await Save(pending);
        Assert.That(Stored().BankedIchor, Is.EqualTo(450));
        Assert.That(Stored().BankedExtract, Is.Zero);
        Assert.That(Stored().BankedGoo, Is.EqualTo(30));
        Assert.That(Stored().BankBalance, Is.EqualTo(25000));
        await Save(pending);
        Assert.That(Stored().BankedIchor, Is.EqualTo(450));
        Assert.That(Stored().BankBalance, Is.EqualTo(25000));
        await Save(Stored().WithBioOrder(new() { [Carapace] = 3 }));
        Assert.That(Stored().BankedIchor, Is.EqualTo(50));
        Assert.That(Stored().BankedExtract, Is.Zero);
        Assert.That(Stored().BioAugments, Does.Contain(Carapace + "=3"));
        await Save(Stored().WithBioOrder(new() { [Carapace] = 0 }));
        Assert.That(Stored().BankedExtract, Is.Zero);
        Assert.That(Stored().BankedIchor, Is.EqualTo(50));

        var db = server.ResolveDependency<IServerDbManager>();
        var copy = new NetUserId(Guid.NewGuid());
        var saved = Stored().WithBioAugments(Stored().BioAugments, extract: 2);
        await db.InitPrefsAsync(copy, saved, default);
        var loaded = (HumanoidCharacterProfile) (await db.GetPlayerPreferencesAsync(copy, default))!.Characters[0];
        Assert.That(WGBankedChemical.SameBalances(saved, loaded));
        Assert.That(loaded.BioAugments, Is.EqualTo(saved.BioAugments));
        Assert.That(loaded.Augments, Is.Empty);
        await pair.CleanReturnAsync();
    }

    /// <summary>Adaptation expires, switches damage types and respects the same suppression as other mutations.</summary>
    [Test]
    public async Task LiveEffects()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid mob = default;

        float Hit(string type)
        {
            var damage = new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>(type), 20);
            var ev = new DamageModifyEvent(damage);
            em.EventBus.RaiseLocalEvent(mob, ev);
            return ev.Damage.DamageDict[type].Float();
        }

        await server.WaitAssertion(() =>
        {
            mob = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var state = new WGBioReserve { Fuel = WGBioReserve.Capacity };
            state.Stages[Mantle] = state.Stages[Marrow] = state.Stages[Carapace] = 3;
            server.System<WGBioAugmentSystem>().Restore(mob, state.Pack());
            var host = em.GetComponent<WGBioHostComponent>(mob);
            var bleed = new WGBloodLostEvent(100);
            em.EventBus.RaiseLocalEvent(mob, ref bleed);
            Assert.That(host.Reserve.Fuel, Is.EqualTo(WGBioReserve.Capacity - WGBioReserve.Units));
            var stamina = new BeforeStaminaDamageEvent(20);
            em.EventBus.RaiseLocalEvent(mob, ref stamina);
            Assert.That(stamina.Value, Is.EqualTo(14).Within(0.01));
            Assert.That(Hit("Caustic"), Is.EqualTo(2).Within(0.01));
            Assert.That(Hit("Heat"), Is.EqualTo(14).Within(0.01));
            Assert.That(Hit("Piercing"), Is.EqualTo(20));
            Assert.That(Hit("Piercing"), Is.EqualTo(11).Within(0.01));
            Assert.That(Hit("Slash"), Is.EqualTo(20));
            Assert.That(Hit("Piercing"), Is.EqualTo(20));
        });
        await pair.RunSeconds(6.5f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Hit("Piercing"), Is.EqualTo(20));
            em.GetComponent<WGBioHostComponent>(mob).Reserve.DormantTicks = 1;
            Assert.That(Hit("Piercing"), Is.EqualTo(20));
            Assert.That(Hit("Caustic"), Is.EqualTo(20));
        });
        await pair.CleanReturnAsync();
    }
}

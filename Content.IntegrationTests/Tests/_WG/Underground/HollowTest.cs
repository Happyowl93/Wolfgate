#nullable enable
using System;
using System.Collections;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Content.IntegrationTests.Tests._WG.Contracts;
using Content.IntegrationTests.Tests._WG.TradeGoods;
using Content.Server._WG.Contracts;
using Content.Server._WG.RoundSetup;
using Content.Server._WG.TradeGoods;
using Content.Server._WG.TradeGoods.Systems;
using Content.Server._WG.Traders;
using Content.Server._WG.WolfChem.Narcotics;
using Content.Server.Stack;
using Content.Shared._WG.Contracts;
using Content.Shared._WG.TradeGoods;
using Content.Shared._WG.Traders;
using Content.Shared.Access.Components;
using Content.Shared.Contraband;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Stacks;
using Content.Shared.Store.Components;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._WG.Underground;

/// <summary>Two Vagrants in the same crew must opt into the same work, even when both have a PDA.</summary>
[TestFixture]
[TestOf(typeof(WGContractSystem))]
public sealed class HollowTest
{
    [Test]
    public async Task PrivateWorkAndSettlement()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var contracts = em.System<WGContractSystem>();
        var heat = em.System<WGNarcoticHeatSystem>();
        var market = em.System<WGMarketCartridgeSystem>();
        var transform = em.System<SharedTransformSystem>();
        var guest = (await server.AddDummySessions(1)).First();
        var prefs = server.ResolveDependency<Content.Server.Preferences.Managers.IServerPreferencesManager>();
        await PoolManager.WaitUntil(server, () => prefs.HavePreferencesLoaded(guest));
        EntityUid central = default, hollow = default, lead = default, partner = default, board = default;
        WGContractHolder first = default, second = default;
        WGContract intro = default!, job = default!;

        EntityUid Vagrant(NetUserId user, string name, EntityUid grid)
        {
            var mob = em.SpawnAttachedTo("MobHuman", new EntityCoordinates(grid, 2.5f, 2.5f));
            var minds = em.System<SharedMindSystem>();
            var mind = minds.CreateMind(user, name);
            minds.TransferTo(mind.Owner, mob);
            Assert.That(contracts.IsIndependent(mob), Is.False);
            em.System<SharedRoleSystem>().MindAddJobRole(mind.Owner, silent: true, jobPrototype: SharedGameTicker.FallbackOverflowJob);
            Assert.That(contracts.IsIndependent(mob), Is.True);
            return mob;
        }

        await server.WaitAssertion(() =>
        {
            EntityUid Grid(string id, int x) => ContractFlowTest.Largest(server,
                ContractFlowTest.Station(server, map, new Vector2(x, 0), id));
            central = Grid("Frontier", 0);
            var publicBoard = em.SpawnAttachedTo("WGContractBoard", new EntityCoordinates(central, 3.5f, 2.5f));
            Assert.That(contracts.PostOffer("WGContractHollowLastOrder"), Is.Null);
            hollow = Grid("Underground", 19000);
            board = em.SpawnAttachedTo("WGContractBoardHollow", new EntityCoordinates(hollow, 3.5f, 2.5f));
            lead = Vagrant(pair.Player!.UserId, "Courier", central);
            partner = Vagrant(guest.UserId, "Navigator", hollow);
            first = contracts.HolderOf(lead)!.Value;
            second = contracts.HolderOf(partner)!.Value;

            job = contracts.PostOffer("WGContractHollowNoQuestions")!;
            Assert.That(contracts.BoardFor(job.Id, lead), Is.Null);
            Assert.That(contracts.TryAccept(lead, job.Id, publicBoard), Is.Not.Null);
            Assert.That(contracts.TryAccept(lead, job.Id, board), Is.Not.Null, "Remote acceptance");
            Assert.That(contracts.State(lead, pda: true).Offers.Any(v => v.Id == job.Id), Is.False);
            Assert.That(market.SeesUnderground(lead), Is.False);
            intro = contracts.PostOffer("WGContractHollowLastOrder")!;
            Assert.That(contracts.TryAccept(lead, intro.Id, publicBoard), Is.Null);
            Assert.That(em.HasComponent<ContrabandComponent>(intro.Items.Single()), Is.False);
            transform.SetCoordinates(intro.Items.Single(), new EntityCoordinates(hollow, 1.5f, 1.5f));
            transform.SetCoordinates(lead, new EntityCoordinates(hollow, 3.5f, 1.5f));
        });

        await pair.RunTicksSync(100);
        await server.WaitAssertion(() =>
        {
            Assert.That(intro.Status, Is.EqualTo(WGContractStatus.Completed));
            Assert.That(market.SeesUnderground(lead), Is.True);
            Assert.That(market.SeesUnderground(partner), Is.False);
            Assert.That(heat.Heat(lead), Is.Zero);
            Assert.That(contracts.State(lead, "Hollow", at: board).Offers.Any(v => v.Id == job.Id), Is.True);
            Assert.That(contracts.TryAccept(lead, job.Id, board), Is.Null);
            Assert.That(em.HasComponent<ContrabandComponent>(job.Items.Single()), Is.True);
            Assert.That(contracts.Sign(partner, board, job), Is.False, "Unrelated visitor signed on");
            var lobbies = SeedCrew(em.System<WGRoundSetupSystem>(), first.User, second.User);
            try
            {
                Assert.That(contracts.State(partner, pda: true).Active, Is.Empty);
                Assert.That(contracts.State(lead, pda: true).Active.Single().Id, Is.EqualTo(job.Id));
                Assert.That(contracts.Sign(partner, board, job), Is.True);
                Assert.That(contracts.Sign(partner, board, job), Is.False);
                Assert.That(contracts.State(partner, pda: true).Active.Single().Id, Is.EqualTo(job.Id));
                Assert.That(heat.Heat(partner), Is.Zero);
                Assert.That(contracts.TryAbandon(second, job.Id), Is.False);
            }
            finally
            {
                lobbies.Remove(-1);
            }

            transform.SetCoordinates(job.Items.Single(), new EntityCoordinates(central, 1.5f, 1.5f));
        });

        await pair.RunTicksSync(100);
        await server.WaitAssertion(() =>
        {
            Assert.That(job.Status, Is.EqualTo(WGContractStatus.Completed));
            Assert.That(contracts.Owed(first), Is.EqualTo(intro.Reward + job.Reward / 2));
            Assert.That(contracts.Owed(second), Is.EqualTo(job.Reward / 2));
            Assert.That(TradeTestHelpers.StackOnMap(em, map.MapId, "Telecrystal"), Is.EqualTo(1));
            foreach (var holder in new[] { first, second })
            {
                Assert.That(contracts.Standing(holder, "WGContractorHollow"), Is.EqualTo(1));
                Assert.That(heat.Heat(contracts.MobOf(holder)!.Value), Is.Positive);
            }

            var premium = contracts.PostOffer("WGContractHollowKingpin")!;
            var listing = contracts.View(premium);
            Assert.That(listing.Location, Does.Contain("NPC").And.Not.Contain("sector radar"));
            Assert.That(listing.Credits, Does.Contain("15 TC").And.Contain("lead only"));
            Assert.That(listing.Briefing, Does.Contain("customs warrant"));
            Assert.That(contracts.Locked(first, premium, lead), Is.Not.Null);
            contracts.GrantStanding(first, "WGContractorHollow", 5);
            Assert.That(contracts.Locked(first, premium, lead), Is.Null);
            var freight = contracts.PostOffer("WGContractHollowManifest")!;
            Assert.That(contracts.ForceAccept(lead, freight.Id, board), Is.True);
            var chute = em.SpawnAttachedTo("WGCargoChuteUnderground", new EntityCoordinates(hollow, 0.5f, 0.5f));
            var price = freight.Reward;
            var crate = em.SpawnAttachedTo(null, map.GridCoords);
            void Sale(EntityUid item, EntityUid seller)
            {
                em.EventBus.RaiseEvent(EventSource.Local, new WGTradeSaleEvent(hollow, chute, "test", 5000, seller, null, item));
            }

            Sale(crate, lead);
            em.EnsureComponent<WGTradeOriginComponent>(crate).Run = "test";
            Sale(crate, partner);
            Assert.That(freight.Delivered, Is.Zero);
            Sale(crate, lead);
            Sale(crate, lead);
            Assert.That(freight.Delivered, Is.EqualTo(1));
            var other = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<WGTradeOriginComponent>(other).Run = "test";
            Sale(other, lead);
            Assert.That(freight.Status, Is.EqualTo(WGContractStatus.Completed));
            Assert.That(freight.Reward, Is.EqualTo(price - 10000));
            Assert.That(TradeTestHelpers.StackOnMap(em, map.MapId, "Telecrystal"), Is.EqualTo(6));
            Assert.That(contracts.Standing(second, "WGContractorHollow"), Is.EqualTo(1));

            // A second, larger job crosses the customs threshold for the lead alone.
            var ring = contracts.PostOffer("WGContractHollowFreightRing")!;
            Assert.That(contracts.ForceAccept(lead, ring.Id, board), Is.True);
            for (var i = 0; i < ring.Count; i++)
            {
                var shipment = em.SpawnAttachedTo(null, map.GridCoords);
                em.EnsureComponent<WGTradeOriginComponent>(shipment).Run = "test";
                Sale(shipment, lead);
            }

            Assert.That(heat.Warrant(lead)?.Description, Does.Contain("illegal work"));
            Assert.That(heat.Warrant(partner), Is.Null);

            // No inherited faction restriction or starting currency.
            var window = em.SpawnAttachedTo("WGHollowVendor", new EntityCoordinates(hollow, 4.5f, 3.5f));
            var store = em.GetComponent<StoreComponent>(window);
            Assert.That(store.Balance["Telecrystal"], Is.EqualTo(FixedPoint2.Zero));
            Assert.That(store.Categories, Is.Not.Empty);
            Assert.That(em.GetComponent<AccessReaderComponent>(window).AccessLists, Is.Empty);

            // The Fixer must reject insufficient standing before taking any crystals.
            var fixer = em.SpawnAttachedTo("WGHollowFixer", new EntityCoordinates(hollow, 2.5f, 3.5f));
            var hands = em.System<SharedHandsSystem>();
            var chips = em.System<StackSystem>().SpawnMultiple("Telecrystal", 13, map.GridCoords).Single();
            hands.PickupOrDrop(partner, chips);
            Assert.That(hands.GetActiveItem(partner), Is.EqualTo(chips));
            void Order()
            {
                var request = new TraderActionEvent(fixer, partner, TraderAction.Hollow, "order");
                em.EventBus.RaiseLocalEvent(fixer, ref request);
                Assert.That(request.Handled, Is.True);
            }

            Order();
            Assert.That(em.GetComponent<StackComponent>(chips).Count, Is.EqualTo(13));
            contracts.GrantStanding(second, "WGContractorHollow", 5);
            Order();
            Assert.That(em.GetComponent<StackComponent>(chips).Count, Is.EqualTo(1));
            Order();
            Assert.That(em.GetComponent<StackComponent>(chips).Count, Is.EqualTo(1));
        });

        await server.RemoveAllDummySessions();
        await pair.CleanReturnAsync();
    }

    /// <summary>Insert membership for one tick without launching a separate ship scenario.</summary>
    private static IDictionary SeedCrew(WGRoundSetupSystem setup, params NetUserId[] users)
    {
        var type = typeof(WGRoundSetupSystem);
        var lobbies = (IDictionary) type.GetField("_lobbies", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(setup)!;
        var lobby = Activator.CreateInstance(type.GetNestedType("Lobby", BindingFlags.NonPublic)!)!;
        var members = (IDictionary) lobby.GetType().GetField("Members")!.GetValue(lobby)!;
        foreach (var user in users)
            members.Add(user, Activator.CreateInstance(type.GetNestedType("Member", BindingFlags.NonPublic)!));
        lobbies.Add(-1, lobby);
        return lobbies;
    }
}

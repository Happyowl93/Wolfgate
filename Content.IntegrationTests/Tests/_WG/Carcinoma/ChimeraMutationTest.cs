#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client.Lobby;
using Content.IntegrationTests.Tests._WG.Numob;
using Content.Server._WG.Augments;
using Content.Server._WG.BioAugments;
using Content.Server._WG.Carcinoma;
using Content.Server.Database;
using Content.Server.Power.Components;
using Content.Server.Preferences.Managers;
using Content.Shared._WG.BioAugments;
using Content.Shared.Actions;
using Content.Shared.Audio;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Preferences;
using Content.Shared.Throwing;
using Robust.Client.State;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._WG.Carcinoma;

/// <summary>Exercise Chimera resource transfers, mixed purchases and live genetic effects.</summary>
[TestFixture]
public sealed class ChimeraMutationTest
{
    private const string Mantle = "WGChimeraMantle";
    private const string Marrow = "WGChimeraMarrow";
    private const string Carapace = "WGChimeraCarapace";

    /// <summary>Harvest an early draw straight into an empty hand and bank it at a powered ATM.</summary>
    [Test]
    public async Task BankHarvestedBladder()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        var user = pair.Player!.UserId;
        var map = await pair.CreateTestMap();
        var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBioAugments("", 0, 0);
        Task save = default!;
        await server.WaitPost(() => save = prefs.SetProfile(user, 0, profile));
        await save;
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 26, 26, gravity: true);
            var at = NumobTestKit.Tile(map, 13, 13);
            var mob = em.SpawnAttachedTo("MobHuman", at);
            server.PlayerMan.SetAttachedEntity(pair.Player, mob);
            server.System<WGAugmentSystem>().Track(user, new WGAugmentSystem.PlayedCharacter(0, EntityUid.Invalid, mob, new(), new()));
            var uid = em.SpawnAttachedTo("WGProgenitorHeart", at);
            var heart = em.GetComponent<WGProgenitorHeartComponent>(uid);
            var hands = server.System<SharedHandsSystem>();
            void Touch() => em.EventBus.RaiseLocalEvent(uid, new InteractHandEvent(mob, uid));

            var jug = em.SpawnAttachedTo("Jug", at);
            Assert.That(hands.TryPickup(mob, jug));
            Touch();
            Assert.That(heart.Growing, Is.False);
            em.DeleteEntity(jug);
            Touch();
            for (var i = 0; i < 30; i++)
                server.System<WGProgenitorHeartSystem>().Pump((uid, heart));
            Touch();
            var held = hands.GetActiveItem(mob);
            Assert.That(held, Is.Not.Null);
            var bladder = held!.Value;
            var chemistry = server.System<SharedSolutionContainerSystem>();
            Assert.That(chemistry.TryGetDrainableSolution(bladder, out _, out var liquid));
            Assert.That(liquid!.Volume, Is.EqualTo(FixedPoint2.New(25)));
            Assert.That(em.GetComponent<AmbientSoundComponent>(bladder).Enabled);
            var atm = em.SpawnAttachedTo("ComputerBankATM", at);
            em.GetComponent<ApcPowerReceiverComponent>(atm).Powered = true;
            em.EventBus.RaiseLocalEvent(bladder, new BeforeRangedInteractEvent(mob, bladder, atm, at, true));
            var stored = (HumanoidCharacterProfile) prefs.GetPreferences(user).Characters[0];
            Assert.That(stored.BankedIchor, Is.EqualTo(25));
            Assert.That(liquid.Volume, Is.EqualTo(FixedPoint2.Zero));
            Assert.That(em.GetComponent<AmbientSoundComponent>(bladder).Enabled, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>The ATM rejects mixed ichor and leaves excess liquid when the bank fills.</summary>
    [Test]
    public async Task IchorDepositLimit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        var user = pair.Player!.UserId;
        var map = await pair.CreateTestMap();
        var solutions = server.System<SharedSolutionContainerSystem>();
        var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBioAugments("", 15, 990);
        Task save = default!;
        await server.WaitPost(() => save = prefs.SetProfile(user, 0, profile));
        await save;
        await server.WaitAssertion(() =>
        {
            var mob = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player, mob);
            server.System<WGAugmentSystem>().Track(user, new WGAugmentSystem.PlayedCharacter(0, EntityUid.Invalid, mob, new(), new()));
            HumanoidCharacterProfile Stored() => (HumanoidCharacterProfile) prefs.GetPreferences(user).Characters[0];
            var vial = em.SpawnAttachedTo("BaseChemistryEmptyVial", map.GridCoords);
            Assert.That(solutions.TryGetDrainableSolution(vial, out var source, out var liquid));
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(mob, vial));
            var atm = em.SpawnAttachedTo("ComputerBankATM", map.GridCoords);
            em.GetComponent<ApcPowerReceiverComponent>(atm).Powered = true;
            void Deposit() => em.EventBus.RaiseLocalEvent(vial,
                new BeforeRangedInteractEvent(mob, vial, atm, map.GridCoords, true));
            Assert.That(solutions.TryAddReagent(source!.Value, "WGProgenitorIchor", 12.5f));
            Assert.That(solutions.TryAddReagent(source.Value, "Water", 1));
            Deposit();
            Assert.That(Stored().BankedIchor, Is.EqualTo(990));
            Assert.That(liquid!.Volume, Is.EqualTo(FixedPoint2.New(13.5f)));
            solutions.RemoveReagent(source.Value, "Water", 1);
            Deposit();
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
            .WithBioAugments("", 60, 349);
        await Save(initial, true);
        var order = new Dictionary<string, int> { ["WGSecondaryHeart"] = 1, [Mantle] = 3, [Carapace] = 1 };
        await Save(Stored().WithBioOrder(order));
        Assert.That(Stored().BioAugments, Is.Empty);
        Assert.That(Stored().BankBalance, Is.EqualTo(100000));
        Assert.That(Stored().BankedIchor, Is.EqualTo(349));
        Assert.That(Stored().BankedGoo, Is.EqualTo(60));
        await Save(Stored().WithBioAugments("", ichor: 800).WithBioOrder(order));
        Assert.That(Stored().BankedIchor, Is.EqualTo(349), "The editor cannot invent ichor.");
        await Save(Stored().WithBioAugments("", ichor: 800), true);
        var pending = Stored().WithBioOrder(order);
        await Save(pending);
        Assert.That(Stored().BankedIchor, Is.EqualTo(450));
        Assert.That(Stored().BankedGoo, Is.EqualTo(30));
        Assert.That(Stored().BankBalance, Is.EqualTo(25000));
        await Save(pending);
        Assert.That(Stored().BankedIchor, Is.EqualTo(450));
        Assert.That(Stored().BankBalance, Is.EqualTo(25000));
        await Save(Stored().WithBioOrder(new() { [Carapace] = 3 }));
        Assert.That(Stored().BankedIchor, Is.EqualTo(50));
        Assert.That(Stored().BioAugments, Does.Contain(Carapace + "=3"));
        await Save(Stored().WithBioOrder(new() { [Carapace] = 0 }));
        Assert.That(Stored().BankedIchor, Is.EqualTo(50));

        var db = server.ResolveDependency<IServerDbManager>();
        var copy = new NetUserId(Guid.NewGuid());
        var saved = Stored();
        await db.InitPrefsAsync(copy, saved, default);
        var loaded = (HumanoidCharacterProfile) (await db.GetPlayerPreferencesAsync(copy, default))!.Characters[0];
        Assert.That(WGBankedChemical.SameBalances(saved, loaded));
        Assert.That(loaded.BioAugments, Is.EqualTo(saved.BioAugments));
        Assert.That(loaded.Augments, Is.Empty);
        await pair.CleanReturnAsync();
    }

    /// <summary>Only a valid floor strike spends serum and starts the action cooldown.</summary>
    [Test]
    public async Task RuptureCast()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var actions = server.System<SharedActionsSystem>();
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 14, 8, gravity: true);
            var caster = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 3, 3));
            em.SpawnAttachedTo("WallSolid", NumobTestKit.Tile(map, 3, 5));
            server.System<WGBioAugmentSystem>().Restore(caster, "Bio:1200:0:0:0:WGChimeraRupture=1");
            var host = em.GetComponent<WGBioHostComponent>(caster);
            var id = host.Actions["WGChimeraRupture"];
            var action = em.GetComponent<WorldTargetActionComponent>(id);
            var cast = (WGBioRuptureEvent) action.Event!;
            var now = server.ResolveDependency<IGameTiming>().CurTime;
            bool Cast(EntityCoordinates point)
            {
                cast.Target = point;
                actions.PerformAction(caster, null, id, action, cast, now, false);
                return cast.Handled;
            }

            var target = NumobTestKit.Tile(map, 9, 3);
            Assert.That(actions.ValidateWorldTarget(caster, target, (id, action)));
            Assert.That(Cast(NumobTestKit.Tile(map, 3, 5)), Is.False);
            Assert.That(Cast(NumobTestKit.Tile(map, 3, 6)), Is.False);
            Assert.That(Cast(NumobTestKit.Tile(map, 10, 3)), Is.False);
            Assert.That(Cast(NumobTestKit.Tile(map, -1, 3)), Is.False);
            Assert.That(host.Reserve.Fuel, Is.EqualTo(10 * WGBioReserve.Units));
            host.Reserve.DormantTicks = 1;
            Assert.That(Cast(target), Is.False);
            host.Reserve.DormantTicks = 0;
            host.Reserve.Fuel = 3 * WGBioReserve.Units;
            Assert.That(Cast(target), Is.False);
            Assert.That(host.Reserve.Fuel, Is.EqualTo(3 * WGBioReserve.Units));
            Assert.That(action.Cooldown, Is.Null);
            Assert.That(em.EntityQuery<WGBioRuptureComponent>().Any(), Is.False);

            host.Reserve.Fuel = 4 * WGBioReserve.Units;
            Assert.That(Cast(target));
            Assert.That(host.Reserve.Fuel, Is.Zero);
            Assert.That(action.Cooldown?.End, Is.EqualTo(now + TimeSpan.FromSeconds(25)));
            Assert.That(em.EntityQuery<WGBioRuptureComponent>().Single().Damage, Is.EqualTo(20));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Blocking the marked tile during the warning prevents the strike.</summary>
    [Test]
    public async Task RuptureBlockedDuringWarning()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var center = NumobTestKit.Tile(map, 5, 5);
        EntityUid bystander = default;
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 10, 10, gravity: true);
            var caster = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 2, 5));
            bystander = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 6, 5));
            server.System<WGBioAugmentSystem>().Restore(caster, "Bio:480:0:0:0:WGChimeraRupture=3");
            var cast = new WGBioRuptureEvent { Performer = caster, Target = center };
            em.EventBus.RaiseLocalEvent(caster, cast);
            Assert.That(cast.Handled);
        });
        await pair.RunSeconds(0.5f);
        await server.WaitPost(() => em.SpawnAttachedTo("WallSolid", center));
        await pair.RunSeconds(1.2f);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<DamageableComponent>(bystander).Damage.DamageDict
                .GetValueOrDefault("Piercing").Int(), Is.Zero);
            Assert.That(em.EntityQuery<WGBioRuptureComponent>().Any(), Is.False);
            Assert.That(em.EntityQuery<MetaDataComponent>().Any(meta =>
                meta.EntityPrototype?.ID == "WGChimeraRuptureStrike"), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>A marked tile hits once, after a dodge window, even if the caster walks into the blast.</summary>
    [TestCase(1, 20)]
    [TestCase(2, 30)]
    [TestCase(3, 40)]
    public async Task RuptureImpact(int stage, int damage)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var center = NumobTestKit.Tile(map, 6, 6);
        EntityUid caster = default, dodger = default, victim = default;
        int Piercing(EntityUid mob) => em.GetComponent<DamageableComponent>(mob)
            .Damage.DamageDict.GetValueOrDefault("Piercing").Int();

        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 12, 12, gravity: true);
            caster = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 3, 6));
            dodger = em.SpawnAttachedTo("MobHuman", center);
            victim = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 9, 6));
            server.System<WGBioAugmentSystem>().Restore(caster, $"Bio:480:0:0:0:WGChimeraRupture={stage}");
            var cast = new WGBioRuptureEvent { Performer = caster, Target = center };
            em.EventBus.RaiseLocalEvent(caster, cast);
            Assert.That(cast.Handled);
        });
        await pair.RunSeconds(1f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Piercing(dodger), Is.Zero);
            Assert.That(em.EntityQuery<WGBioRuptureComponent>().Count(), Is.EqualTo(1));
            var transform = server.System<SharedTransformSystem>();
            transform.SetCoordinates(dodger, NumobTestKit.Tile(map, 6, 9));
            transform.SetCoordinates(caster, NumobTestKit.Tile(map, 5, 6));
            transform.SetCoordinates(victim, center);
        });
        await pair.RunSeconds(0.7f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Piercing(victim), Is.EqualTo(damage));
            Assert.That(Piercing(caster), Is.Zero);
            Assert.That(Piercing(dodger), Is.Zero);
            Assert.That(em.EntityQuery<WGBioRuptureComponent>().Any(), Is.False);
        });
        await pair.RunSeconds(1f);
        await server.WaitAssertion(() => Assert.That(Piercing(victim), Is.EqualTo(damage)));
        await pair.CleanReturnAsync();
    }

    /// <summary>Old DNA grants three actions without passive mitigation. Recoil respects cover and suppression.</summary>
    [Test]
    public async Task Recoil()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 12, 12, gravity: true);
            var mob = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 5, 5));
            var near = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 6, 5));
            var hidden = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 5, 7));
            em.SpawnAttachedTo("WallSolid", NumobTestKit.Tile(map, 5, 6));
            var state = new WGBioReserve { Fuel = WGBioReserve.Capacity };
            state.Stages[Mantle] = state.Stages[Marrow] = state.Stages[Carapace] = 3;
            server.System<WGBioAugmentSystem>().Restore(mob, state.Pack());
            var host = em.GetComponent<WGBioHostComponent>(mob);
            Assert.That(host.Actions, Has.Count.EqualTo(3));
            var stamina = new BeforeStaminaDamageEvent(20);
            em.EventBus.RaiseLocalEvent(mob, ref stamina);
            Assert.That(stamina.Value, Is.EqualTo(20));
            foreach (var type in new[] { "Caustic", "Heat", "Piercing", "Piercing" })
            {
                var damage = new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>(type), 20);
                var ev = new DamageModifyEvent(damage);
                em.EventBus.RaiseLocalEvent(mob, ev);
                Assert.That(ev.Damage.DamageDict[type], Is.EqualTo(FixedPoint2.New(20)));
            }

            var cast = new WGVisceralRecoilEvent { Performer = mob };
            host.Reserve.DormantTicks = 1;
            em.EventBus.RaiseLocalEvent(mob, cast);
            Assert.That(cast.Handled, Is.False);
            host.Reserve.DormantTicks = 0;
            em.EventBus.RaiseLocalEvent(mob, cast);
            Assert.That(cast.Handled);
            Assert.That(host.Reserve.Fuel, Is.EqualTo(WGBioReserve.Capacity - 4 * WGBioReserve.Units));
            Assert.That(em.HasComponent<ThrownItemComponent>(near));
            Assert.That(em.HasComponent<ThrownItemComponent>(mob), Is.False);
            Assert.That(em.HasComponent<ThrownItemComponent>(hidden), Is.False);
            Assert.That(em.EntityQuery<MetaDataComponent>().Any(m => m.EntityPrototype?.ID == "WGChimeraShockwave"));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Vaulting spends serum only on launch and leaves a short-lived strand behind.</summary>
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task Vault(int stage)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid caster = default;
        bool Anchor() => em.EntityQuery<MetaDataComponent>().Any(m => m.EntityPrototype?.ID == "WGChimeraAnchor");
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 15, 10, gravity: true);
            caster = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 3, 3));
            em.SpawnAttachedTo("WallSolid", NumobTestKit.Tile(map, 3, 4));
            server.System<WGBioAugmentSystem>().Restore(caster, $"Bio:1200:0:0:0:WGChimeraMarrow={stage}");
            var host = em.GetComponent<WGBioHostComponent>(caster);
            var id = host.Actions[Marrow];
            var action = em.GetComponent<WorldTargetActionComponent>(id);
            var cast = (WGMarrowVaultEvent) action.Event!;
            bool Cast(int x, int y)
            {
                cast.Target = NumobTestKit.Tile(map, x, y);
                server.System<SharedActionsSystem>().PerformAction(caster, null, id, action, cast,
                    server.ResolveDependency<IGameTiming>().CurTime, false);
                return cast.Handled;
            }

            Assert.That(Cast(3, 5), Is.False);
            Assert.That(Cast(7 + stage, 3), Is.False);
            Assert.That(host.Reserve.Fuel, Is.EqualTo(10 * WGBioReserve.Units));
            Assert.That(Cast(6 + stage, 3));
            Assert.That(host.Reserve.Fuel, Is.EqualTo(7 * WGBioReserve.Units));
            Assert.That(action.Cooldown, Is.Not.Null);
            Assert.That(Anchor());
            Assert.That(em.HasComponent<ThrownItemComponent>(caster));
        });
        await pair.RunSeconds(1);
        await server.WaitAssertion(() =>
        {
            Assert.That(Anchor(), Is.False);
            Assert.That(em.GetComponent<TransformComponent>(caster).Coordinates.Position.X,
                Is.GreaterThan(NumobTestKit.Tile(map, 5, 3).Position.X));
        });
        await pair.CleanReturnAsync();
    }

    /// <summary>Ribs leave occupied tiles open and collapse when broken or when their timer expires.</summary>
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task Rampart(int stage)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        var ribs = new List<EntityUid>();
        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 14, 10, gravity: true);
            var caster = em.SpawnAttachedTo("MobHuman", NumobTestKit.Tile(map, 3, 4));
            var occupied = NumobTestKit.Tile(map, 6, 3);
            em.SpawnAttachedTo("MobHuman", occupied);
            server.System<WGBioAugmentSystem>().Restore(caster, $"Bio:1200:0:0:0:WGChimeraCarapace={stage}");
            var host = em.GetComponent<WGBioHostComponent>(caster);
            var cast = new WGRibRampartEvent { Performer = caster, Target = occupied };
            em.EventBus.RaiseLocalEvent(caster, cast);
            Assert.That(cast.Handled, Is.False);
            cast.Target = NumobTestKit.Tile(map, 6, 4);
            em.EventBus.RaiseLocalEvent(caster, cast);
            Assert.That(cast.Handled);
            Assert.That(host.Reserve.Fuel, Is.EqualTo(4 * WGBioReserve.Units));
            var query = em.EntityQueryEnumerator<MetaDataComponent, TimedDespawnComponent>();
            while (query.MoveNext(out var uid, out var meta, out var timer))
            {
                if (meta.EntityPrototype?.ID != "WGChimeraRibs")
                    continue;

                Assert.That(timer.Lifetime, Is.EqualTo(2 + 2 * stage));
                Assert.That(em.GetComponent<TransformComponent>(uid).Coordinates, Is.Not.EqualTo(occupied));
                ribs.Add(uid);
            }

            Assert.That(ribs, Has.Count.EqualTo(2));
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            server.System<DamageableSystem>().TryChangeDamage(ribs[0], new DamageSpecifier(blunt, 60), true);
        });
        await pair.RunSeconds(0.5f);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.Deleted(ribs[0]));
            Assert.That(em.Deleted(ribs[1]), Is.False);
        });
        await pair.RunSeconds(2 + 2 * stage);
        await server.WaitAssertion(() => Assert.That(em.Deleted(ribs[1])));
        await pair.CleanReturnAsync();
    }
}

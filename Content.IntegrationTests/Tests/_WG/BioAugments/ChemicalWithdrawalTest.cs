#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Client._NF.Bank.UI;
using Content.IntegrationTests.Tests._WG.CombatConsole;
using Content.Server._WG.Augments;
using Content.Server._WG.BioAugments;
using Content.Server.Power.Components;
using Content.Server.Preferences.Managers;
using Content.Shared._NF.Bank;
using Content.Shared._NF.Bank.Components;
using Content.Shared._WG.BioAugments;
using Content.Shared.Cargo.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Preferences;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._WG.BioAugments;

/// <summary>Exercise the personal ATM message, private balance and physical payout together.</summary>
[TestFixture]
[TestOf(typeof(WGBioAugmentSystem))]
public sealed class ChemicalWithdrawalTest
{
    [TestCase("ComputerBankATM", 119, "LargeBeaker", "beaker")]
    [TestCase("ComputerBankATM", 120, "LargeBeaker", "beaker")]
    [TestCase("ComputerWithdrawBankATM", 121, "MetalBarrelBlack", "tank")]
    [TestCase("ComputerBankATM", 1000, "MetalBarrelBlack", "tank")]
    public async Task WithdrawFromAtm(string prototype, int amount, string vessel, string solution)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var (server, client) = (pair.Server, pair.Client);
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var prefs = server.ResolveDependency<IServerPreferencesManager>();
        var player = pair.Player!;
        var user = player.UserId;
        var initial = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBioAugments("", 1000);
        HumanoidCharacterProfile Stored() => (HumanoidCharacterProfile) prefs.GetPreferences(user).Characters[0];
        Task save = Task.CompletedTask;
        await server.WaitPost(() => save = prefs.SetProfile(user, 0, initial));
        await save;
        EntityUid atm = default;
        EntityUid mob = default;
        Task<bool> stale = default!;
        await server.WaitAssertion(() =>
        {
            mob = em.SpawnEntity("MobHuman", map.GridCoords);
            em.EnsureComponent<BankAccountComponent>(mob);
            server.PlayerMan.SetAttachedEntity(player, mob);
            server.System<WGAugmentSystem>().Track(user, new WGAugmentSystem.PlayedCharacter(0, EntityUid.Invalid, mob, new(), new()));
            prefs.ResendPreferences(user);
            atm = em.SpawnEntity(prototype, map.GridCoords);
            var power = em.GetComponent<ApcPowerReceiverComponent>(atm);
            void Request(string id, int units) => em.EventBus.RaiseLocalEvent(atm,
                new WGWithdrawChemicalMessage(id, units) { UiKey = BankATMMenuUiKey.ATM, Actor = mob });
            power.Powered = false;
            Request("WGBlackGoo", 1);
            power.NeedsPower = false;
            power.Powered = true;
            Request("Water", 1);
            Request("WGBlackGoo", 0);
            Request("WGBlackGoo", -1);
            Request("WGBlackGoo", 1001);
            stale = prefs.TryChangeChemicalBalance(user, 0, Stored().WithName("Stale"), WGBankedChemical.BlackGoo, -1);
            Assert.That(Stored().BankedGoo, Is.EqualTo(1000));
        });
        Assert.That(await stale, Is.False);
        await pair.RunTicksSync(10);
        await server.WaitPost(() => em.System<SharedUserInterfaceSystem>().OpenUi(atm, BankATMMenuUiKey.ATM, mob));
        await pair.RunTicksSync(20);
        var ui = client.ResolveDependency<IUserInterfaceManager>();
        BoxContainer Reserves() => ui.WindowRoot.Children.Single(c => c is BankATMMenu or WithdrawBankATMMenu)
            .FindControl<BoxContainer>("ChemicalReserves");
        await client.WaitAssertion(() =>
        {
            var row = Reserves().Children.OfType<BoxContainer>().Single();
            var edit = row.Children.OfType<LineEdit>().Single();
            var button = row.Children.OfType<Button>().Single();
            edit.SetText("1001", true);
            Assert.That(button.Disabled, Is.True);
            edit.SetText(amount.ToString(), true);
            Assert.That(button.Disabled, Is.False);
            WGButtonTestInput.Click(button);
            Assert.That(button.Disabled, Is.True);
        });
        await pair.RunTicksSync(20);
        await server.WaitAssertion(() =>
        {
            Assert.That(Stored().BankedGoo, Is.EqualTo(1000 - amount));
            var output = em.EntityQuery<MetaDataComponent>().Single(m => m.EntityPrototype?.ID == vessel).Owner;
            Assert.That(em.GetComponent<TransformComponent>(output).MapID, Is.EqualTo(map.MapId));
            Assert.That(em.GetComponent<StaticPriceComponent>(output).Price, Is.Zero);
            var solutions = server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(output, solution, out _, out var liquid), Is.True);
            Assert.That(liquid!.Volume, Is.EqualTo(FixedPoint2.New(amount)));
            Assert.That(liquid.GetTotalPrototypeQuantity("WGBlackGoo"), Is.EqualTo(liquid.Volume));
        });
        await client.WaitAssertion(() =>
        {
            var row = Reserves().Children.OfType<BoxContainer>().Single();
            row.Children.OfType<LineEdit>().Single().SetText((1001 - amount).ToString(), true);
            Assert.That(row.Children.OfType<Button>().Single().Disabled, Is.True, "The balance must refresh after payout.");
        });
        await pair.CleanReturnAsync();
    }
}

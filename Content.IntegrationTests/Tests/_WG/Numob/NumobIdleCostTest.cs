#nullable enable
using System.Linq;
using Content.Server._WG.Numob;
using Content.Server.NPC.Components;
using Content.Server.NPC.Systems;
using Content.Shared._Onyx.Wounds;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._WG.Numob;

/// <summary>
/// What numob spends on mobs nobody is near: a chore keeps a mob awake in low energy, a walk in low energy is steered
/// on fewer ticks and still arrives, and a rescuer still finds its fallen from the shared list.
/// </summary>
[TestFixture]
[TestOf(typeof(NumobSystem))]
public sealed class NumobIdleCostTest
{
    [Test]
    public async Task ChoreKeepsMobAwakeInLowEnergyTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            NumobTestKit.Floor(pair, map, 3, 3);
            var entMan = server.EntMan;
            var ai = entMan.System<NumobSystem>();
            var mob = NumobTestKit.Mob(entMan, NumobTestKit.Merc, NumobTestKit.Tile(map, 1, 1), true);
            var senses = entMan.GetComponent<MobSensesComponent>(mob);

            Assert.That(ai.KeepAwake(mob, false, unhurried: true), Is.True, "a mob with a chore was let sleep");
            Assert.That(senses.LowEnergy, Is.True, "a chore nobody watches ran at full rate");
            Assert.That(ai.KeepAwake(mob, true, unhurried: true), Is.True);
            Assert.That(senses.LowEnergy, Is.False, "a mob with a player near stayed in low energy");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LowEnergyWalkArrivesOnFewerSteersTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entMan = server.EntMan;

        await server.WaitPost(() => NumobTestKit.Floor(pair, map, 16, 3, gravity: true));
        await server.WaitRunTicks(30);
        await NumobTestKit.StayAwake(pair, async () =>
        {
            EntityUid mob = default;
            await server.WaitPost(() =>
            {
                mob = NumobTestKit.Mob(entMan, NumobTestKit.Merc, NumobTestKit.Tile(map, 1, 1), true);
                var senses = entMan.GetComponent<MobSensesComponent>(mob);
                senses.NextSense = server.ResolveDependency<IGameTiming>().CurTime + TimeSpan.FromHours(1);
                senses.LowEnergy = true;
                entMan.System<NPCSteeringSystem>().Register(mob, NumobTestKit.Tile(map, 14, 1));
            });

            var walking = 0;
            var steered = 0;
            var last = GameTick.Zero;
            var status = SteeringStatus.Moving;
            for (var i = 0; i < 900 && status == SteeringStatus.Moving; i++)
            {
                await server.WaitRunTicks(1);
                await server.WaitPost(() =>
                {
                    var steering = entMan.GetComponent<NPCSteeringComponent>(mob);
                    var senses = entMan.GetComponent<MobSensesComponent>(mob);
                    status = steering.Status;
                    if (steering.CurrentPath.Count > 0)
                    {
                        walking++;
                        if (senses.SteeredTick != last)
                            steered++;
                    }

                    last = senses.SteeredTick;
                });
            }

            Assert.Multiple(() =>
            {
                Assert.That(status, Is.EqualTo(SteeringStatus.InRange), "the walk did not arrive");
                Assert.That(walking, Is.GreaterThan(0), "Precondition: the mob never had a path to walk");
                Assert.That(steered, Is.LessThan(walking), "a low energy walk was steered on every tick");
            });
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RescuerFindsFallenAllyTest()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entMan = server.EntMan;

        await server.WaitPost(() => NumobTestKit.Floor(pair, map, 14, 3, gravity: true));
        await server.WaitRunTicks(30);
        await NumobTestKit.StayAwake(pair, async () =>
        {
            EntityUid rescuer = default;
            EntityUid fallen = default;
            await server.WaitAssertion(() =>
            {
                NumobTestKit.FillAir(pair, map);
                rescuer = NumobTestKit.Mob(entMan, NumobTestKit.Merc, NumobTestKit.Tile(map, 1, 1), true);
                fallen = NumobTestKit.Mob(entMan, NumobTestKit.Merc, NumobTestKit.Tile(map, 4, 1));
                entMan.SpawnEntity("MedicalBed", NumobTestKit.Tile(map, 11, 1));
                entMan.EnsureComponent<MobRescueComponent>(rescuer);
                Assert.That(entMan.System<NumobSystem>().IsAlly(rescuer, fallen), Is.True, "Precondition: the two are no allies.");

                // A hand free to pull with.
                var hands = entMan.System<SharedHandsSystem>();
                foreach (var held in hands.EnumerateHeld(rescuer).ToArray())
                {
                    hands.TryDrop(rescuer, held, checkActionBlocker: false);
                }

                var torso = entMan.System<SharedBodySystem>().GetBodyChildren(fallen)
                    .First(part => part.Component.PartType == BodyPartType.Torso).Id;
                var blow = new DamageSpecifier { DamageDict = { ["Blunt"] = 250 } };
                Assert.That(entMan.System<WoundDamageRoutingSystem>().TryApplyPartDamage(fallen, torso, blow), Is.True);
            });

            var taken = false;
            for (var i = 0; i < 30 && !taken; i++)
            {
                await server.WaitRunTicks(10);
                await server.WaitPost(() => taken = entMan.GetComponent<MobRescueComponent>(rescuer).Body == fallen);
            }

            await server.WaitAssertion(() =>
            {
                Assert.That(entMan.System<NumobSystem>().IsDowned(fallen), Is.True, "Precondition: the blow did not put the ally down.");
                Assert.That(taken, Is.True, "the rescuer never took on its fallen ally");
            });
        });

        await pair.CleanReturnAsync();
    }
}

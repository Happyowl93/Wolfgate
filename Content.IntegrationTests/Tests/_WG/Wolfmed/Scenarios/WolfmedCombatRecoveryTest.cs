#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.Server._WG.Synthetics;
using Content.Server._WG.Wolfmed.Consciousness;
using Content.Server.Medical.SuitSensors;
using Content.Shared._Onyx.Wounds;
using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared._WG.Wolfmed.Reagents;
using Content.Shared.Body.Part;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Medical.SuitSensor;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._WG.Wolfmed.Scenarios;

/// <summary>Functional condition, persistent injuries and timed recovery across body types.</summary>
[TestFixture, TestOf(typeof(WolfmedConsciousnessSystem))]
public sealed class WolfmedCombatRecoveryTest : WolfmedGameTest
{
    [TestCase("MobHuman", "WGWolfmedGunshotWound", WolfmedCondition.Incapacitated)]
    [TestCase("MobIPC", "WGWolfmedDentWound", WolfmedCondition.Offline)]
    [TestCase("MobSynth", "WGWolfmedDentWound", WolfmedCondition.Offline)]
    public async Task SevereInjuryRequiresTreatment(string species, string injury, WolfmedCondition expected)
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var s = new WolfmedScenario(SEntMan);
            var body = SEntMan.SpawnAtPosition(species, map.GridCoords);
            var wounds = SEntMan.System<WoundSystem>();
            var vitals = s.Vitals(body);
            var torso = wounds.CreateOrMergeWound(s.Part(body, BodyPartType.Torso), injury, 110);
            var head = wounds.CreateOrMergeWound(s.Part(body, BodyPartType.Head), injury, 110);
            Assert.That(torso, Is.Not.Null);
            Assert.That(head, Is.Not.Null);
            SEntMan.System<WolfmedPainReliefSystem>().AddDose(body, "stim", WolfmedPainReliefTier.Emergency,
                0, TimeSpan.FromSeconds(15), 0);
            s.Consciousness.Refresh(body);
            Assert.That(vitals.Reading.Condition, Is.EqualTo(expected));
            Assert.That(vitals.TraumaLocked, Is.True);
            Assert.That(s.Consciousness.GetWakeWindow(body), Is.Null);
            Assert.That(s.Life.InArrest(body), Is.False);
            if (expected == WolfmedCondition.Offline)
                Assert.That(SEntMan.System<WGChassisPanelSystem>().TryReboot(body, body), Is.False);

            wounds.ChangeSeverity(head!.Value, -50);
            s.Consciousness.Refresh(body);
            Assert.That(vitals.TraumaLocked, Is.True, "a partial repair inside the recovery band woke the patient");
            wounds.CloseWound(head.Value);
            s.Consciousness.Refresh(body);
            Assert.That(vitals.TraumaLocked, Is.False);
            Assert.That(s.State(body), Is.Not.EqualTo(WolfmedConsciousness.Unconscious));
            Assert.That(SEntMan.HasComponent<WolfmedRecoveringComponent>(body), Is.True);
        });
    }

    [Test]
    public async Task WorseWoundCannotWakePatient()
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var s = new WolfmedScenario(SEntMan);
            var body = SEntMan.SpawnAtPosition("MobHuman", map.GridCoords);
            var torso = s.Part(body, BodyPartType.Torso);
            var wounds = SEntMan.System<WoundSystem>();
            Assert.That(wounds.CreateOrMergeWound(torso, "BluntWound", 200), Is.Not.Null);
            s.Consciousness.Refresh(body);
            Assert.That(s.Vitals(body).TraumaLocked, Is.True);

            var crush = wounds.CreateOrMergeWound(torso, "BluntWound", 20);
            Assert.That(crush, Is.Not.Null);
            Assert.That(SEntMan.GetComponent<WoundComponent>(crush!.Value).Prototype.Id,
                Is.EqualTo("WGWolfmedCrushInjuryWound"));
            s.Consciousness.Refresh(body);
            Assert.That(s.Vitals(body).TraumaLocked, Is.True);
            wounds.TreatWound(crush.Value, 50);
            s.Consciousness.Refresh(body);
            Assert.That(s.Vitals(body).TraumaLocked, Is.False);
        });
    }

    [Test]
    public async Task ArmorAndAnalgesicCannotPreventPainDown()
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var s = new WolfmedScenario(SEntMan);
            var body = SEntMan.SpawnAtPosition("MobHuman", map.GridCoords);
            var suit = SEntMan.SpawnAtPosition("ClothingOuterHardsuitUsspM10", map.GridCoords);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(body, suit, "outerClothing", force: true));
            var pain = SEntMan.System<PainSystem>();
            SEntMan.System<WolfmedPainReliefSystem>().AddDose(body, "weak", WolfmedPainReliefTier.Weak,
                20, TimeSpan.FromSeconds(30), 0);
            pain.SetPain(s.Part(body, BodyPartType.Torso), 100);
            pain.SetPain(s.Part(body, BodyPartType.Head), 60);
            s.Consciousness.Refresh(body);
            Assert.That(s.State(body), Is.EqualTo(WolfmedConsciousness.Downed));
            Assert.That(s.Vitals(body).Reading.Reserve, Is.Zero);
        });
    }

    /// <summary>Isolation mutes pain but cannot conceal a broken chassis from the structural check.</summary>
    [Test]
    public async Task IsolatedLimbStillCounts()
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var s = new WolfmedScenario(SEntMan);
            var body = SEntMan.SpawnAtPosition("MobIPC", map.GridCoords);
            var arm = s.Part(body, BodyPartType.Arm, BodyPartSymmetry.Left);
            var wounds = SEntMan.System<WoundSystem>();
            Assert.That(wounds.CreateOrMergeWound(arm, "WGWolfmedDentWound", 80), Is.Not.Null);
            s.Consciousness.Refresh(body);
            var before = s.Vitals(body).Trauma;
            Assert.That(before, Is.Positive);
            Assert.That(SEntMan.System<WGChassisIsolationSystem>().TryIsolate(arm), Is.True);
            s.Consciousness.Refresh(body);
            Assert.That(s.Vitals(body).Trauma, Is.EqualTo(before).Within(0.001f));
        });
    }

    /// <summary>A worn frame takes longer to boot after each overload and eventually needs repair.</summary>
    [Test]
    public async Task RepeatedOverloadNeedsRepair()
    {
        var map = await CreateTestMap();
        var s = new WolfmedScenario(SEntMan);
        EntityUid body = default;
        EntityUid head = default;
        EntityUid torso = default;
        await Server.WaitAssertion(() =>
        {
            body = SEntMan.SpawnAtPosition("MobIPC", map.GridCoords);
            var wounds = SEntMan.System<WoundSystem>();
            head = s.Part(body, BodyPartType.Head);
            torso = s.Part(body, BodyPartType.Torso);
            Assert.That(wounds.CreateOrMergeWound(head, "WGWolfmedDentWound", 70), Is.Not.Null);
            Assert.That(wounds.CreateOrMergeWound(torso, "WGWolfmedDentWound", 70), Is.Not.Null);
        });

        var previous = 10d;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await Server.WaitAssertion(() =>
            {
                var pain = SEntMan.System<PainSystem>();
                pain.SetPain(torso, 135);
                pain.SetPain(head, 135);
                s.Consciousness.Refresh(body);
                var comp = s.Vitals(body);
                Assert.That(comp.Overloads, Is.EqualTo(attempt));
                Assert.That(comp.TraumaLocked, Is.EqualTo(attempt == 3));
                if (attempt < 3)
                {
                    Assert.That(comp.Reading.Condition, Is.EqualTo(WolfmedCondition.Rebooting));
                    var duration = (comp.PainFaintUntil!.Value - comp.PainFaintStart!.Value).TotalSeconds;
                    Assert.That(duration, Is.GreaterThan(previous));
                    previous = duration;
                }
                else
                {
                    Assert.That(comp.Reading.Condition, Is.EqualTo(WolfmedCondition.Offline));
                    Assert.That(s.Consciousness.GetWakeWindow(body), Is.Null);
                }
            });
            if (attempt < 3)
                await RunSeconds(32);
        }
    }

    [Test]
    public async Task StimCannotRenewDuringContinuousExposure()
    {
        var map = await CreateTestMap();
        var body = EntityUid.Invalid;
        await Server.WaitPost(() => body = SEntMan.SpawnAtPosition("MobHuman", map.GridCoords));
        for (var second = 0; second <= 32; second++)
        {
            await Server.WaitAssertion(() =>
            {
                var relief = SEntMan.System<WolfmedPainReliefSystem>();
                relief.AddDose(body, "stim", WolfmedPainReliefTier.Emergency, 0, TimeSpan.FromSeconds(15), 0);
                if (second == 0)
                    Assert.That(relief.LiftsUnconscious(body), Is.True);
                if (second == 18)
                    Assert.That(relief.InCrash(body), Is.True);
                if (second == 32)
                    Assert.That(relief.LiftsUnconscious(body), Is.False);
            });
            await RunSeconds(1);
        }
    }

    [Test]
    public async Task SensorModesRoundTrip()
    {
        var map = await CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var s = new WolfmedScenario(SEntMan);
            var body = SEntMan.SpawnAtPosition("MobHuman", map.GridCoords);
            var uniform = SEntMan.SpawnAtPosition("ClothingUniformJumpsuitColorGrey", map.GridCoords);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(body, uniform, "jumpsuit", force: true));
            var sensor = SEntMan.GetComponent<SuitSensorComponent>(uniform);
            var sensors = SEntMan.System<SuitSensorSystem>();
            s.SetBlood(body, 0.45f);
            foreach (var mode in Enum.GetValues<SuitSensorMode>())
            {
                sensors.SetSensor((uniform, sensor), mode);
                var status = sensors.GetSensorState(uniform);
                if (mode == SuitSensorMode.SensorOff)
                {
                    Assert.That(status, Is.Null);
                    continue;
                }

                Assert.That(status, Is.Not.Null);
                var packet = sensors.SuitSensorToPacket(status!);
                var decoded = sensors.PacketToSuitSensor(packet)!;
                Assert.That(decoded.IsAlive, Is.True);
                Assert.That(decoded.Coordinates.HasValue, Is.EqualTo(mode == SuitSensorMode.SensorCords));
                if (mode == SuitSensorMode.SensorBinary)
                {
                    Assert.That(packet.ContainsKey(SuitSensorConstants.NET_WOLFMED), Is.False);
                    Assert.That(decoded.DamagePercentage, Is.Null);
                }
                else
                {
                    Assert.That(decoded.Reading?.Condition, Is.EqualTo(WolfmedCondition.Downed));
                    Assert.That(decoded.Reading?.Cause, Is.EqualTo(WolfmedCause.Blood));
                    Assert.That(decoded.DamagePercentage, Is.EqualTo(1f));
                }
            }
        });
    }

    /// <summary>Sample a fixed exposure followed by a minute without intervention. Missing events stay null.</summary>
    [Test]
    public async Task CombatTimings()
    {
        var map = await CreateTestMap();
        var s = new WolfmedScenario(SEntMan);
        var cases = new Dictionary<EntityUid, Sample>();
        await Server.WaitAssertion(() =>
        {
            s.SetAir(map.MapUid, true);
            s.KeepGrid(map.Grid);
            foreach (var species in new[] { "MobHuman", "MobIPC", "MobSynth" })
            foreach (var armor in new[] { "", "ClothingOuterHardsuitEngineering", "ClothingOuterHardsuitUsspM10" })
            foreach (var tier in species == "MobHuman"
                         ? new[] { WolfmedPainReliefTier.None, WolfmedPainReliefTier.Strong, WolfmedPainReliefTier.Emergency }
                         : new[] { WolfmedPainReliefTier.None })
            {
                var body = SEntMan.SpawnAtPosition(species, map.GridCoords);
                cases.Add(body, new Sample($"{species} {armor} {tier}"));
                if (armor != "")
                {
                    var suit = SEntMan.SpawnAtPosition(armor, map.GridCoords);
                    Assert.That(SEntMan.System<InventorySystem>().TryEquip(body, suit, "outerClothing", force: true));
                }
                if (tier != WolfmedPainReliefTier.None)
                    SEntMan.System<WolfmedPainReliefSystem>().AddDose(body, "benchmark", tier,
                        tier == WolfmedPainReliefTier.Strong ? 55 : 0, TimeSpan.FromSeconds(15), 0);
            }
        });

        for (var second = 1; second <= 72; second++)
        {
            await RunSeconds(1);
            await Server.WaitPost(() =>
            {
                foreach (var (body, sample) in cases)
                {
                    if (sample.Dead != null)
                        continue;
                    if (second <= 12 && SEntMan.EntityExists(body))
                        SEntMan.System<WoundDamageRoutingSystem>().TryApplyPartDamage(body,
                            s.Part(body, BodyPartType.Torso), WolfmedScenario.Spec("Blunt", 20));
                    if (!SEntMan.EntityExists(body) || SEntMan.System<MobStateSystem>().IsDead(body))
                    {
                        sample.Dead = second;
                        continue;
                    }
                    var vitals = s.Vitals(body);
                    if (vitals.State != WolfmedConsciousness.Up)
                        sample.Down ??= second;
                    else if (sample.Down != null)
                        sample.Recovered ??= second;
                    if (vitals.TraumaLocked)
                        sample.Incapacitated ??= second;
                    if (s.Life.InArrest(body))
                        sample.Arrest ??= second;
                }
            });
        }

        foreach (var sample in cases.Values)
            TestContext.Out.WriteLine($"{sample.Name} down={sample.Down} trauma={sample.Incapacitated} " +
                                      $"arrest={sample.Arrest} dead={sample.Dead} up={sample.Recovered}");
        Assert.That(cases.Values, Has.Some.Matches<Sample>(sample => sample.Down != null));
    }

    private sealed class Sample(string name)
    {
        public readonly string Name = name;
        public int? Down, Incapacitated, Arrest, Dead, Recovered;
    }
}

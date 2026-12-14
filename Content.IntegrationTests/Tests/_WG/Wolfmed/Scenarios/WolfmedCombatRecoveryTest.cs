#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client._WG.Wolfmed.Overlays;
using Content.Server._WG.Synthetics;
using Content.Server._WG.Wolfmed.Consciousness;
using Content.Server.Medical.SuitSensors;
using Content.Shared._Onyx.Wounds;
using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared._WG.Wolfmed.Reagents;
using Content.Shared.Body.Part;
using Content.Shared.Damage;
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

    /// <summary>Every state has a distinct silhouette, even with color removed.</summary>
    [Test]
    public async Task MeterStates()
    {
        var marks = new HashSet<string>();
        foreach (var state in Enum.GetValues<WolfmedCondition>())
        {
            using var image = WolfmedMeter.Render(state, 0, false);
            var mark = new System.Text.StringBuilder();
            for (var y = 2; y <= 6; y++)
            for (var x = 12; x <= 16; x++)
                mark.Append(image[x, y].R == 255 && image[x, y].G == 255 && image[x, y].B == 255 ? '#' : '.');

            Assert.That(marks.Add(mark.ToString()), Is.True, state.ToString());
        }

        Assert.That(WolfmedMeter.Fill(0), Is.Zero);
        Assert.That(WolfmedMeter.Fill(1), Is.EqualTo(1));
        Assert.That(WolfmedMeter.Fill(100), Is.EqualTo(16));

        await Client.WaitAssertion(() =>
        {
            var meters = CEntMan.System<WolfmedMeterSystem>();
            foreach (var state in Enum.GetValues<WolfmedCondition>())
            {
                var reading = new WolfmedReading(state, state switch
                {
                    WolfmedCondition.Functional => 100,
                    WolfmedCondition.Wounded => 70,
                    WolfmedCondition.Severe => 1,
                    _ => 0,
                });
                var texture = meters.Meter(reading);
                Assert.That(texture.Width, Is.EqualTo(WolfmedMeter.Width));
                Assert.That(texture.Height, Is.EqualTo(WolfmedMeter.Height));
                Assert.That(meters.Meter(reading), Is.SameAs(texture));
            }
        });
    }

    /// <summary>Sample twelve impacts and a minute of recovery. The fluid control isolates delayed failure.</summary>
    [TestCase("Blunt")]
    [TestCase("Piercing")]
    [TestCase("Heat")]
    [TestCase("Mixed")]
    public async Task CombatTimings(string exposure)
    {
        var map = await CreateTestMap();
        var s = new WolfmedScenario(SEntMan);
        var cases = new Dictionary<EntityUid, Sample>();
        const string military = "ClothingOuterHardsuitUsspM10";
        EntityUid extraHit = default;
        EntityUid refilled = default;
        EntityUid untreated = default;
        await Server.WaitAssertion(() =>
        {
            s.SetAir(map.MapUid, true);
            s.KeepGrid(map.Grid);
            if (exposure == "Blunt")
            {
                EntityUid SpawnControl(string label)
                {
                    var body = SEntMan.SpawnAtPosition("MobSynth", map.GridCoords);
                    var suit = SEntMan.SpawnAtPosition(military, map.GridCoords);
                    Assert.That(SEntMan.System<InventorySystem>().TryEquip(body, suit, "outerClothing", force: true));
                    cases.Add(body, new Sample($"Blunt MobSynth M10 {label}"));
                    return body;
                }

                refilled = SpawnControl("fluid control");
                extraHit = SpawnControl("extra impact");
            }

            foreach (var species in new[] { "MobHuman", "MobIPC", "MobSynth" })
            foreach (var armor in new[] { "", "ClothingOuterHardsuitEngineering", military })
            foreach (var tier in species == "MobHuman"
                         ? new[] { WolfmedPainReliefTier.None, WolfmedPainReliefTier.Strong, WolfmedPainReliefTier.Emergency }
                         : new[] { WolfmedPainReliefTier.None })
            {
                if (tier != WolfmedPainReliefTier.None && exposure != "Blunt")
                    continue;

                var body = SEntMan.SpawnAtPosition(species, map.GridCoords);
                if (species == "MobSynth" && armor == military)
                    untreated = body;
                cases.Add(body, new Sample($"{exposure} {species} {armor} {tier}"));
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
                    if (second <= (body == extraHit ? 13 : 12) && SEntMan.EntityExists(body))
                    {
                        var hit = exposure == "Mixed" ? WolfmedScenario.Spec("Blunt", 10) +
                            WolfmedScenario.Spec("Piercing", 10) : WolfmedScenario.Spec(exposure, 20);
                        SEntMan.System<WoundDamageRoutingSystem>().TryApplyPartDamage(body,
                            s.Part(body, BodyPartType.Torso), hit);
                    }
                    if (!SEntMan.EntityExists(body) || SEntMan.System<MobStateSystem>().IsDead(body))
                    {
                        sample.Dead = second;
                        continue;
                    }
                    if (body == refilled && second > 12)
                        s.SetBlood(body, 1f);

                    var vitals = s.Vitals(body);
                    if (second is 1 or 13 or 41 or 72)
                    {
                        var torso = s.Part(body, BodyPartType.Torso);
                        var wounds = SEntMan.System<WoundSystem>().GetWounds((torso, SEntMan.GetComponent<WoundableComponent>(torso)));
                        var findings = string.Join(",", wounds.Select(w => $"{w.Comp.Prototype.Id}={w.Comp.Severity}"));
                        if (second == 13)
                        {
                            sample.Damage = SEntMan.GetComponent<DamageableComponent>(torso).TotalDamage.Float();
                            sample.Reserve = vitals.Reading.Reserve;
                        }
                        sample.Trace.Add($"{sample.Name} t={second} {vitals.Reading.Condition}/{vitals.Cause} " +
                            $"damage={SEntMan.GetComponent<DamageableComponent>(torso).TotalDamage} " +
                            $"pain={s.Consciousness.GetUncappedPain(body):F1} load={vitals.Trauma:F3} " +
                            $"fluid={vitals.BloodFraction:F3} core={s.Life.GetBrainActivity(body):F3} {findings}");
                    }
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
        {
            foreach (var line in sample.Trace)
                TestContext.Out.WriteLine(line);
            TestContext.Out.WriteLine($"{sample.Name} down={sample.Down} trauma={sample.Incapacitated} " +
                                      $"arrest={sample.Arrest} dead={sample.Dead} up={sample.Recovered}");
        }
        Assert.That(cases.Values, Has.All.Matches<Sample>(sample => sample.Damage > 0 || sample.Dead <= 13));
        if (exposure == "Heat")
            Assert.That(cases.Values, Has.All.Matches<Sample>(sample => sample.Incapacitated == null));
        if (exposure != "Blunt")
            return;

        var patient = cases[untreated];
        var control = cases[refilled];
        Assert.Multiple(() =>
        {
            Assert.That(patient.Damage, Is.EqualTo(144f).Within(0.1f));
            Assert.That(control.Damage, Is.EqualTo(patient.Damage));
            Assert.That(patient.Reserve, Is.EqualTo(1), "an upright patient showed zero reserve");
            Assert.That(patient.Incapacitated, Is.InRange(25, 60), "expected delayed failure from fluid loss");
            Assert.That(patient.Recovered, Is.Null);
            Assert.That(cases[extraHit].Incapacitated, Is.InRange(13, 15), "a further impact should cross the threshold");
            Assert.That(control.Dead, Is.Null);
            Assert.That(control.Down, Is.Null, "the refilled chassis failed with unchanged wounds");
        });
    }

    private sealed class Sample(string name)
    {
        public readonly string Name = name;
        public readonly List<string> Trace = new();
        public float Damage;
        public byte Reserve;
        public int? Down, Incapacitated, Arrest, Dead, Recovered;
    }
}

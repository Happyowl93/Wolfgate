using System.Collections.Generic;
using System.Numerics;
using Content.Client._White.Overlays;
using Content.Client.Overlays;
using Content.Shared._White.Overlays;
using Content.Shared._WG.Augments;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Flash.Components;
using Content.Shared.Overlays;
using Content.Shared.Preferences;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._WG.Augments;

/// <summary>
/// The Tapetum eyes: a body that gets them gets thermal and night vision and an action for each. One steps the night
/// vision through every phosphor and then off, the other switches thermal, which pulses on the client instead of staying
/// on, and the two run together; on the server and on the owner's client.
/// </summary>
[TestFixture]
[TestOf(typeof(WGThermalTintsSystem))]
public sealed class AugmentThermalEyesTest
{
    [Test]
    public async Task CycleTest()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();

        EntityUid body = default;
        List<Color> phosphors = default!;
        Color thermalColor = default;
        Vector3 thermalTint = default;
        await server.WaitAssertion(() =>
        {
            body = entities.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, body);
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithAugments(
                new Dictionary<WGAugmentPlace, WGAugmentChoice> { [WGAugmentSlot.Eyes] = new("WGAugmentThermalTintEyes", null) });
            var ev = new WGApplyAugmentsEvent(profile);
            entities.EventBus.RaiseLocalEvent(body, ref ev);

            Assert.That(entities.TryGetComponent<WGThermalTintsComponent>(body, out var eyes), "The eyes gave no tints.");
            Assert.That(entities.TryGetComponent<ThermalVisionComponent>(body, out var thermal), "The eyes gave no thermal vision.");
            Assert.That(eyes!.ActionEntity, Is.Not.Null, "The eyes gave no night-vision action.");
            Assert.That(eyes.ThermalActionEntity, Is.Not.Null, "The eyes gave no thermal action.");
            Assert.That(thermal!.ToggleActionEntity, Is.Null, "The thermal vision kept its own toggle.");
            Assert.That(thermal.IsActive, Is.False);
            Assert.That(entities.TryGetComponent<NightVisionComponent>(body, out var night), "The eyes gave no night vision.");
            Assert.That(night!.Enabled, Is.False);
            Assert.That(night.ActionEntity, Is.Null, "The night vision has its own toggle.");
            Assert.That(entities.HasComponent<EyeProtectionComponent>(body));
            Assert.That(entities.HasComponent<FlashImmunityComponent>(body), Is.False, "The eyes are flash-proof.");
            Assert.That(eyes.Phosphors, Has.Count.GreaterThan(1));
            phosphors = eyes.Phosphors;
            thermalColor = eyes.ThermalColor;
            thermalTint = eyes.ThermalTint;
        });
        await pair.RunTicksSync(5);

        var overlays = client.ResolveDependency<IOverlayManager>();
        var clientBody = pair.ToClientUid(body);

        async Task Cycle()
        {
            await server.WaitPost(() =>
                entities.EventBus.RaiseLocalEvent(body, new WGCycleThermalTintEvent { Performer = body }));
            await pair.RunTicksSync(5);
        }

        async Task ToggleThermal()
        {
            await server.WaitPost(() =>
                entities.EventBus.RaiseLocalEvent(body, new WGToggleThermalPulseEvent { Performer = body }));
            await pair.RunTicksSync(5);
        }

        async Task AssertState(int index, bool isThermal)
        {
            var isNight = index >= 0;
            var state = $"phosphor {index}, thermal {isThermal}";
            await server.WaitAssertion(() =>
            {
                var thermal = entities.GetComponent<ThermalVisionComponent>(body);
                var night = entities.GetComponent<NightVisionComponent>(body);
                var eyes = entities.GetComponent<WGThermalTintsComponent>(body);
                Assert.That(eyes.Index, Is.EqualTo(index));
                Assert.That(eyes.Thermal, Is.EqualTo(isThermal));
                Assert.That(thermal.IsActive, Is.EqualTo(isThermal), $"Thermal is wrong at {state}.");
                Assert.That(night.Enabled, Is.EqualTo(isNight), $"Night vision is wrong at {state}.");
                if (isThermal)
                    Assert.That(thermal.Color, Is.EqualTo(thermalColor));
                if (isNight)
                    Assert.That(night.PhosphorColor, Is.EqualTo(phosphors[index]));
            });
            await client.WaitAssertion(() =>
            {
                var thermal = client.EntMan.GetComponent<ThermalVisionComponent>(clientBody);
                var night = client.EntMan.GetComponent<NightVisionComponent>(clientBody);
                var eyes = client.EntMan.GetComponent<WGThermalTintsComponent>(clientBody);
                Assert.That(thermal.IsActive, Is.EqualTo(isThermal), $"The client's thermal is wrong at {state}.");
                Assert.That(overlays.HasOverlay<ThermalVisionOverlay>(), Is.EqualTo(isThermal), $"The thermal overlay is wrong at {state}.");
                Assert.That(eyes.PulseElapsed != null, Is.EqualTo(isThermal), $"The thermal pulse is wrong at {state}.");
                Assert.That(night.Enabled, Is.EqualTo(isNight), $"The client's night vision is wrong at {state}.");
                Assert.That(overlays.HasOverlay<NightVisionOverlay>(), Is.EqualTo(isNight), $"The night overlay is wrong at {state}.");
                if (isNight)
                {
                    Assert.That(night.PhosphorColor, Is.EqualTo(phosphors[index]), $"The client's phosphor is wrong at {state}.");
                    // The phosphor is only drawn by the goggle shader.
                    Assert.That(overlays.TryGetOverlay<NightVisionOverlay>(out var drawn));
                    Assert.That(drawn!.GogglesEnabled, $"{state} draws no phosphor tint.");
                    Assert.That(drawn.PhosphorColor, Is.EqualTo(phosphors[index]));
                }
                if (!isThermal)
                    return;
                Assert.That(thermal.PulseTime, Is.EqualTo(eyes.PulseFade), "The thermal vision doesn't pulse.");
                Assert.That(thermal.Color, Is.EqualTo(thermalColor));
                Assert.That(Vector3.Distance(thermal.Tint, thermalTint), Is.LessThan(0.001f), $"The client's wash is wrong at {state}.");
            });
        }

        await AssertState(-1, false);
        for (var i = 0; i < phosphors.Count; i++)
        {
            await Cycle();
            await AssertState(i, false);
        }

        await Cycle();
        await AssertState(-1, false);

        await ToggleThermal();
        await AssertState(-1, true);

        // Thermal comes on with a pulse that fades out, then fires again after its interval, staying on throughout.
        var clientEyes = client.EntMan.GetComponent<WGThermalTintsComponent>(clientBody);
        var clientThermal = client.EntMan.GetComponent<ThermalVisionComponent>(clientBody);
        await client.WaitAssertion(() =>
        {
            Assert.That(clientThermal.PulseAccumulator, Is.LessThan(clientThermal.PulseTime), "Thermal came on without a pulse.");
            Assert.That(clientEyes.PulseFade, Is.LessThan(clientEyes.PulseInterval), "The pulses overlap.");
        });
        var tickSeconds = (float) client.Timing.TickPeriod.TotalSeconds;
        await pair.RunTicksSync((int) MathF.Ceiling((clientEyes.PulseFade + 0.2f) / tickSeconds));
        await client.WaitAssertion(() =>
        {
            Assert.That(clientThermal.PulseAccumulator, Is.GreaterThanOrEqualTo(clientThermal.PulseTime), "The pulse didn't fade.");
            Assert.That(clientThermal.IsActive, "Thermal went off between pulses.");
        });
        await pair.RunTicksSync((int) MathF.Ceiling((clientEyes.PulseInterval - clientEyes.PulseFade) / tickSeconds));
        await client.WaitAssertion(() =>
        {
            Assert.That(clientThermal.PulseAccumulator, Is.LessThan(clientThermal.PulseTime), "Thermal didn't pulse again.");
            Assert.That(overlays.HasOverlay<ThermalVisionOverlay>(), "The thermal overlay went away.");
        });

        // Night vision runs alongside it, and stays on when thermal goes off.
        await Cycle();
        await AssertState(0, true);
        await ToggleThermal();
        await AssertState(0, false);

        await server.WaitPost(() => entities.DeleteEntity(body));
        await pair.CleanReturnAsync();
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._WG.BodyRig;
using Content.Shared._Mono.Traits.Physical;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.CharacterSize;
using Content.Shared._WG.MeridianTraits.Hemophage;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Preferences;
using Robust.Client.ResourceManagement;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._WG.CharacterSize;

/// <summary>Size changes across cloning, appearance layers, equipment and live configuration.</summary>
public sealed class CharacterSizeReviewTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private void Resize(float scale)
    {
        var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human");
        SEntMan.System<SharedHumanoidAppearanceSystem>().LoadProfile(SPlayer,
            profile.WithCharacterAppearance(profile.Appearance.WithWidth(scale).WithHeight(scale)));
    }

    [Test]
    public async Task StoredCloneKeepsSizeAndFlatBonuses()
    {
        await Server.WaitAssertion(() =>
        {
            var stamina = SEntMan.GetComponent<StaminaComponent>(SPlayer);
            var baseline = stamina.CritThreshold;
            var humanoid = SEntMan.GetComponent<HumanoidAppearanceComponent>(SPlayer);
            humanoid.Height = humanoid.Width = 2f;
            SEntMan.System<BodyRigSystem>().FitStored(SPlayer, null);
            Assert.That(SEntMan.System<BodyRigShapeSystem>().Metrics(SPlayer).Height, Is.EqualTo(2f));
            var vigor = SEntMan.EnsureComponent<VigorComponent>(SPlayer);
            Assert.That(stamina.CritThreshold, Is.EqualTo(baseline * 1.1f + vigor.StaminaBonus).Within(0.001f));
            Resize(1f);
            Assert.That(stamina.CritThreshold, Is.EqualTo(baseline + vigor.StaminaBonus).Within(0.001f));
            Resize(2f);
            Resize(2f);
            Assert.That(stamina.CritThreshold, Is.EqualTo(baseline * 1.1f + vigor.StaminaBonus).Within(0.001f));
            SEntMan.RemoveComponent<VigorComponent>(SPlayer);
            var lethargy = SEntMan.EnsureComponent<LethargyComponent>(SPlayer);
            Resize(1f);
            Assert.That(stamina.CritThreshold, Is.EqualTo(baseline - lethargy.StaminaPenalty).Within(0.001f));
        });
    }

    [Test]
    public async Task ExertionCapsTheModifiedDamage()
    {
        await Server.WaitAssertion(() =>
        {
            var stamina = SEntMan.System<StaminaSystem>();
            SEntMan.EnsureComponent<WGHemophageComponent>(SPlayer).Dormant = true;
            stamina.TakeStaminaDamage(SPlayer, 2f, damageLimit: 4f);
            Assert.That(stamina.GetStaminaDamage(SPlayer), Is.EqualTo(3f));
            stamina.TakeStaminaDamage(SPlayer, 1f, damageLimit: 4f);
            Assert.That(stamina.GetStaminaDamage(SPlayer), Is.EqualTo(4f));
        });
    }

    [Test]
    public async Task SeatRejectionPreservesTheCurrentSeat()
    {
        EntityUid first = default;
        await Server.WaitAssertion(() =>
        {
            Resize(2f);
            first = SEntMan.SpawnAttachedTo("WGReinforcedChair", SEntMan.GetCoordinates(TargetCoords));
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(SPlayer, null, first), Is.True);
        });
        await RunTicks(30); // Let the unbuckle cooldown expire before either attempt.
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetCoordinates(TargetCoords);
            var fragile = SEntMan.SpawnAttachedTo("ChairWood", coords);
            var next = SEntMan.SpawnAttachedTo("WGReinforcedChair", coords);
            var buckle = SEntMan.System<SharedBuckleSystem>();
            var seat = SEntMan.GetComponent<BuckleComponent>(SPlayer);
            Assert.That(buckle.TryBuckle(SPlayer, null, fragile), Is.False);
            Assert.That(seat.BuckledTo, Is.EqualTo(first));
            Assert.That(buckle.TryBuckle(SPlayer, null, next), Is.True);
            Assert.That(seat.BuckledTo, Is.EqualTo(next));
        });
    }

    [Test]
    public async Task QuickSwapKeepsTheOldGarmentUntilCompletion()
    {
        EntityUid old = default;
        EntityUid suit = default;
        await Server.WaitAssertion(() =>
        {
            Resize(2f);
            var coords = SEntMan.GetCoordinates(TargetCoords);
            old = SEntMan.SpawnAttachedTo("ClothingOuterCoatLab", coords);
            suit = SEntMan.SpawnAttachedTo("ClothingOuterHardsuitBasic", coords);
            var inventory = SEntMan.System<InventorySystem>();
            Assert.That(inventory.TryEquip(SPlayer, old, "outerClothing", force: true), Is.True);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickup(SPlayer, suit), Is.True);
            SEntMan.EventBus.RaiseLocalEvent(suit, new UseInHandEvent(SPlayer));
            Assert.That(inventory.TryGetSlotEntity(SPlayer, "outerClothing", out var current), Is.True);
            Assert.That(current, Is.EqualTo(old));
        });
        await RunTicks(200);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<InventorySystem>().TryGetSlotEntity(SPlayer, "outerClothing", out var current), Is.True);
            Assert.That(current, Is.EqualTo(suit));
            Assert.That(SEntMan.System<SharedHandsSystem>().IsHolding(SPlayer, old), Is.True);
        });
    }

    [Test]
    public async Task LiveSettingsRefreshMovementAndPulling()
    {
        await Server.WaitAssertion(() =>
        {
            Resize(2f);
            var speed = SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer);
            var acceleration = speed.Acceleration;
            var weightless = speed.WeightlessAcceleration;
            var crate = SEntMan.SpawnAttachedTo("CrateGenericSteel", SEntMan.GetCoordinates(TargetCoords));
            Assert.That(SEntMan.System<PullingSystem>().TryStartPull(SPlayer, crate), Is.True);
            var walk = speed.CurrentWalkSpeed;
            var config = Server.CfgMan;
            var movement = config.GetCVar(CharacterSizeCVars.Movement);
            var handling = config.GetCVar(CharacterSizeCVars.Handling);
            try
            {
                config.SetCVar(CharacterSizeCVars.Movement, false);
                Assert.That(speed.Acceleration, Is.GreaterThan(acceleration));
                Assert.That(speed.WeightlessAcceleration, Is.GreaterThan(weightless));
                config.SetCVar(CharacterSizeCVars.Handling, false);
                Assert.That(speed.CurrentWalkSpeed, Is.LessThan(walk));
            }
            finally
            {
                config.SetCVar(CharacterSizeCVars.Movement, movement);
                config.SetCVar(CharacterSizeCVars.Handling, handling);
            }
        });
    }

    [Test]
    public async Task WideMarkingsLimitBothSliders()
    {
        await Server.WaitAssertion(() =>
        {
            var tail = new Marking("TailShadekinBigTwoColored", 4);
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Shadekin");
            var appearance = profile.Appearance.WithMarkings(new List<Marking> { tail }).WithWidth(2f).WithHeight(2f);
            var valid = HumanoidCharacterAppearance.EnsureValid(appearance, profile.Species, profile.Sex);
            Assert.That((valid.Width, valid.Height), Is.EqualTo((1f, 1.25f)));
            Assert.That(CharacterFrame.For(new BodyRigData(), appearance), Is.EqualTo(new CharacterFrame(32, 32)));
            var shape = SEntMan.System<BodyRigShapeSystem>();
            Assert.That(shape.Measurements(SEntMan.SpawnAttachedTo("MobCarp", SEntMan.GetCoordinates(TargetCoords))),
                Does.Not.Contain(" cm"));
        });
    }

    [Test]
    public async Task MarkingDimensionsMatchPackagedServerLimits()
    {
        await Client.WaitAssertion(() =>
        {
            var cache = Client.ResolveDependency<IResourceCache>();
            var prototypes = Client.ResolveDependency<IPrototypeManager>();
            var sprites = prototypes.EnumeratePrototypes<MarkingPrototype>().SelectMany(p => p.Sprites)
                .Concat(prototypes.EnumeratePrototypes<HumanoidSpeciesSpriteLayer>().Select(p => p.BaseSprite));
            foreach (var path in sprites.OfType<SpriteSpecifier.Rsi>().Select(rsi => rsi.RsiPath).Distinct())
            {
                var size = cache.GetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / path).RSI.Size;
                var frame = CharacterFrame.Layer(path);
                Assert.That(frame.Width, Is.EqualTo(Math.Max(32, size.X)), path.ToString());
                Assert.That(frame.Height, Is.EqualTo(Math.Max(32, size.Y)), path.ToString());
            }
        });
    }
}

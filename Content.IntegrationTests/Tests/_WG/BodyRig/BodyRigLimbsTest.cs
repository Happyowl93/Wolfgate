using System.Linq;
using Content.Client._WG.CharacterStudio;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._WG.GearMounts;
using Content.Shared.Inventory;
using Content.Server._WG.BodyRig;
using Content.Shared._WG.BodyRig;
using Content.Shared._Shitmed.Body.Events;
using Content.Shared._Shitmed.Humanoid.Events;
using Content.Shared._WG.Wolfmed.Consciousness;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Movement.Components;
using Content.Shared.Standing;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using ClientBodyRigSystem = Content.Client._WG.BodyRig.BodyRigSystem;
using ServerBodyRigSystem = Content.Server._WG.BodyRig.BodyRigSystem;

namespace Content.IntegrationTests.Tests._WG.BodyRig;

/// <summary>
/// A human given a custom body gets the limbs its parts call for: four arms make four hands, a body of just a torso
/// and a head has no limbs and needs no legs to stand, and a tail can carry the body and hold items. The client draws
/// the body in place of the species' own.
/// </summary>
[TestOf(typeof(ServerBodyRigSystem))]
public sealed class BodyRigLimbsTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    /// <summary>The human template with a second pair of arms and hands, from the client's copy of the human art.</summary>
    private BodyRigData FourArms(BodyRigData human)
    {
        var rig = human.Clone();
        foreach (var arm in new[] { 2, 3 })
        {
            var hand = rig.Parts.FindIndex(p => p.Kind == BodyRigKind.Hand && p.Side == rig.Parts[arm].Side);
            var extraArm = rig.Parts[arm].Clone();
            rig.Parts.Add(extraArm);
            var extraHand = rig.Parts[hand].Clone();
            extraHand.Parent = rig.Parts.Count - 1;
            rig.Parts.Add(extraHand);
        }

        return rig;
    }

    [Test]
    public async Task LimbsFollowTheBody()
    {
        var server = SEntMan.System<ServerBodyRigSystem>();
        var client = CEntMan.System<ClientBodyRigSystem>();
        var bodies = SEntMan.System<SharedBodySystem>();

        BodyRigData human = default!;
        await Client.WaitPost(() => human = client.Template("Human", Sex.Male)!);
        Assert.That(human, Is.Not.Null, "The client couldn't read the human art.");

        var fourArms = FourArms(human);
        var rock = human.Clone();
        rock.Parts.RemoveRange(2, rock.Parts.Count - 2);
        Assert.Multiple(() =>
        {
            Assert.That(BodyRigRules.Validate(fourArms.Clone(), BodyRigRules.Limits.Default), Is.Null);
            Assert.That(BodyRigRules.Validate(rock.Clone(), BodyRigRules.Limits.Default), Is.Null);
        });

        var hash = ServerBodyRigSystem.Hash(fourArms);
        await Client.WaitPost(() => client.Remember(hash, fourArms));

        await Server.WaitAssertion(() =>
        {
            var humanoid = SEntMan.GetComponent<HumanoidAppearanceComponent>(SPlayer);
            humanoid.BodyRig = hash;
            SEntMan.Dirty(SPlayer, humanoid);
            server.FitLimbs(SPlayer, hash, fourArms);

            var hands = SEntMan.GetComponent<HandsComponent>(SPlayer);
            var arms = bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Arm).Count();
            Assert.Multiple(() =>
            {
                Assert.That(arms, Is.EqualTo(4));
                Assert.That(hands.Count, Is.EqualTo(4));
                Assert.That(SEntMan.GetComponent<BodyComponent>(SPlayer).RequiredLegs, Is.EqualTo(2));
                Assert.That(SEntMan.GetComponent<BodyRigLimbsComponent>(SPlayer).Parts, Has.Count.EqualTo(fourArms.Parts.Count),
                    "Every part with a role should be tied to a body part.");
            });
        });

        await RunTicks(10);

        await Client.WaitAssertion(() =>
        {
            var sprite = CEntMan.GetComponent<SpriteComponent>(CPlayer);
            var sprites = CEntMan.System<SpriteSystem>();
            Assert.Multiple(() =>
            {
                Assert.That(client.IsWorn(CPlayer), Is.True, "The client doesn't draw the custom body.");
                Assert.That(sprites.LayerMapTryGet((CPlayer, sprite), ClientBodyRigSystem.BodyKey, out _, false), Is.True);
                Assert.That(sprites.LayerMapTryGet((CPlayer, sprite), HumanoidVisualLayers.Chest, out var chest, false)
                            && sprite[chest].Visible, Is.False, "The species' chest still shows.");
            });
        });

        await Server.WaitAssertion(() =>
        {
            server.FitLimbs(SPlayer, ServerBodyRigSystem.Hash(rock), rock);

            Assert.Multiple(() =>
            {
                Assert.That(bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Arm), Is.Empty);
                Assert.That(bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Leg), Is.Empty);
                Assert.That(bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Head).Count(), Is.EqualTo(1),
                    "The head holds the brain and must stay.");
                Assert.That(SEntMan.GetComponent<HandsComponent>(SPlayer).Count, Is.Zero);
                Assert.That(SEntMan.GetComponent<BodyComponent>(SPlayer).RequiredLegs, Is.Zero);
                Assert.That(SEntMan.Deleted(SPlayer), Is.False);
            });
        });
    }

    /// <summary>
    /// A body that walks on one tail, which also holds things: it stands and has a hand in the tail, and losing the
    /// tail drops what it held and brings the body down.
    /// </summary>
    [Test]
    public async Task TailCarriesAndHolds()
    {
        var server = SEntMan.System<ServerBodyRigSystem>();
        var client = CEntMan.System<ClientBodyRigSystem>();
        var bodies = SEntMan.System<SharedBodySystem>();
        var hands = SEntMan.System<SharedHandsSystem>();
        var standing = SEntMan.System<StandingStateSystem>();

        BodyRigData human = default!;
        await Client.WaitPost(() => human = client.Template("Human", Sex.Male)!);

        // Legs and feet go; a tail hangs from the torso in their place.
        var rig = human.Clone();
        var legArt = rig.Parts[4].Pixels;
        rig.Parts.RemoveRange(4, 4);
        rig.Parts.Add(new BodyRigPart
        {
            Name = "tail",
            Kind = BodyRigKind.Tail,
            Abilities = BodyRigAbility.Moves | BodyRigAbility.Holds,
            Parent = 0,
            Pixels = (byte[]) legArt.Clone(),
        });

        Assert.That(BodyRigRules.Validate(rig.Clone(), BodyRigRules.Limits.Default), Is.Null);

        EntityUid tail = default;
        EntityUid item = default;
        const string tailHand = "body_part_slot_tail";
        await Server.WaitAssertion(() =>
        {
            // Not a human's speed, so a tail that took the default instead of the species' legs shows.
            foreach (var (leg, _) in bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Leg))
            {
                SEntMan.GetComponent<MovementBodyPartComponent>(leg).SprintSpeed = 3f;
            }

            var humanoid = SEntMan.GetComponent<HumanoidAppearanceComponent>(SPlayer);
            humanoid.BodyRig = ServerBodyRigSystem.Hash(rig);
            SEntMan.Dirty(SPlayer, humanoid);
            server.FitLimbs(SPlayer, humanoid.BodyRig, rig);

            var body = SEntMan.GetComponent<BodyComponent>(SPlayer);
            tail = bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Tail).Single().Id;
            Assert.Multiple(() =>
            {
                Assert.That(bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Leg), Is.Empty);
                Assert.That(body.RequiredLegs, Is.EqualTo(1));
                Assert.That(body.LegEntities, Is.EquivalentTo(new[] { tail }), "The tail should carry the body.");
                Assert.That(standing.IsDown(SPlayer), Is.False);
                Assert.That(SEntMan.GetComponent<HandsComponent>(SPlayer).Count, Is.EqualTo(3));
                Assert.That(hands.TryGetHand(SPlayer, tailHand, out _), Is.True, "The tail should hold things.");
            });

            item = SEntMan.SpawnEntity("Crowbar", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            Assert.That(hands.TryPickup(SPlayer, item, tailHand), Is.True);
        });

        // Wolfmed looks at the legs on its own clock, so standing has to last.
        await RunSeconds(5);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(standing.IsDown(SPlayer), Is.False, "A body that moves on a tail shouldn't count as legless.");
                Assert.That(SEntMan.HasComponent<WolfmedDownedComponent>(SPlayer), Is.False);
                Assert.That(SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer).BaseSprintSpeed, Is.EqualTo(3f).Within(0.01f),
                    "The tail should move the body at its species' speed.");
                Assert.That(hands.IsHolding(SPlayer, item), Is.True);
            });

            // A tail switched off by its wounds neither carries nor holds, until it is switched on again.
            var off = new BodyPartEnableChangedEvent(false);
            SEntMan.EventBus.RaiseLocalEvent(tail, ref off);
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<BodyComponent>(SPlayer).LegEntities, Is.Empty);
                Assert.That(hands.TryGetHand(SPlayer, tailHand, out _), Is.False);
            });

            var on = new BodyPartEnableChangedEvent(true);
            SEntMan.EventBus.RaiseLocalEvent(tail, ref on);
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<BodyComponent>(SPlayer).LegEntities, Does.Contain(tail));
                Assert.That(hands.TryGetHand(SPlayer, tailHand, out _), Is.True);
            });

            hands.TryPickup(SPlayer, item, tailHand);
        });

        await RunSeconds(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(hands.IsHolding(SPlayer, item), Is.True);
            var torso = SEntMan.GetComponent<BodyComponent>(SPlayer).RootContainer.ContainedEntity!.Value;
            Assert.That(bodies.DetachPart(torso, "tail", tail), Is.True);

            var body = SEntMan.GetComponent<BodyComponent>(SPlayer);
            Assert.Multiple(() =>
            {
                Assert.That(body.LegEntities, Is.Empty);
                Assert.That(standing.IsDown(SPlayer), Is.True, "Losing the only thing it walks on should bring it down.");
                Assert.That(hands.TryGetHand(SPlayer, tailHand, out _), Is.False);
                Assert.That(hands.IsHolding(SPlayer, item), Is.False, "The lost tail should drop what it held.");
                Assert.That(SEntMan.GetComponent<HandsComponent>(SPlayer).Count, Is.EqualTo(2));
            });
        });
    }

    /// <summary>Giving up a custom body takes back the hands and the footing its parts gave.</summary>
    [Test]
    public async Task DroppingTheBodyTakesItsAbilitiesBack()
    {
        var server = SEntMan.System<ServerBodyRigSystem>();
        var client = CEntMan.System<ClientBodyRigSystem>();
        var bodies = SEntMan.System<SharedBodySystem>();
        var hands = SEntMan.System<SharedHandsSystem>();

        BodyRigData rig = default!;
        await Client.WaitPost(() => rig = client.Template("Human", Sex.Male)!);
        rig.Parts.Add(new BodyRigPart
        {
            Name = "tail",
            Kind = BodyRigKind.Tail,
            Abilities = BodyRigAbility.Moves | BodyRigAbility.Holds,
            Parent = 0,
            Pixels = (byte[]) rig.Parts[4].Pixels.Clone(),
        });

        await Server.WaitAssertion(() =>
        {
            var humanoid = SEntMan.GetComponent<HumanoidAppearanceComponent>(SPlayer);
            humanoid.BodyRig = ServerBodyRigSystem.Hash(rig);
            server.FitLimbs(SPlayer, humanoid.BodyRig, rig);
            var tail = bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Tail).Single().Id;
            Assert.That(SEntMan.GetComponent<BodyComponent>(SPlayer).LegEntities, Does.Contain(tail));

            humanoid.BodyRig = null;
            var loaded = new ProfileLoadFinishedEvent();
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, loaded);
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<BodyComponent>(SPlayer).LegEntities, Does.Not.Contain(tail));
                Assert.That(hands.TryGetHand(SPlayer, "body_part_slot_tail", out _), Is.False);
                Assert.That(SEntMan.HasComponent<BodyRigLimbsComponent>(SPlayer), Is.False);
            });
        });
    }

    /// <summary>A body an admin takes off leaves nothing behind that would never be taken back, and its wearer on its feet.</summary>
    [Test]
    public async Task TakingTheBodyOffTakesItsAbilitiesBack([Values] bool legs)
    {
        var server = SEntMan.System<ServerBodyRigSystem>();
        var client = CEntMan.System<ClientBodyRigSystem>();
        var bodies = SEntMan.System<SharedBodySystem>();
        var hands = SEntMan.System<SharedHandsSystem>();

        BodyRigData rig = default!;
        await Client.WaitPost(() => rig = client.Template("Human", Sex.Male)!.Clone());
        if (!legs)
        {
            for (var i = rig.Parts.Count - 1; i >= 0; i--)
            {
                if (rig.Parts[i].Kind is BodyRigKind.Leg or BodyRigKind.Foot)
                    StudioBody.Remove(rig, i);
            }
        }

        rig.Parts.Add(new BodyRigPart
        {
            Name = "tail",
            Kind = BodyRigKind.Tail,
            Abilities = BodyRigAbility.Moves | BodyRigAbility.Holds,
            Parent = 0,
            Mount = "WGGearMountPack",
            Pixels = (byte[]) rig.Parts[4].Pixels.Clone(),
        });
        var slot = WGGearMount.SlotName(rig.Parts.Count - 1, "WGGearMountPack");

        EntityUid tail = default;
        await Server.WaitAssertion(() =>
        {
            var humanoid = SEntMan.GetComponent<HumanoidAppearanceComponent>(SPlayer);
            humanoid.BodyRig = ServerBodyRigSystem.Hash(rig);
            server.FitLimbs(SPlayer, humanoid.BodyRig, rig);
            tail = bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Tail).Single().Id;
            Assert.That(SEntMan.System<InventorySystem>().HasSlot(SPlayer, slot), Is.True);
            Assert.That(hands.TryGetHand(SPlayer, "body_part_slot_tail", out _), Is.True);
            // A lost arm leaves a socket open.
            var arm = bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Arm).First().Id;
            SEntMan.System<SharedTransformSystem>().DetachEntity(arm, SEntMan.GetComponent<TransformComponent>(arm));
        });
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(bodies.GetBodyChildren(SPlayer).Any(part => SEntMan.HasComponent<BodyRigSocketsComponent>(part.Id)), Is.True);
            server.TakeOff((SPlayer, SEntMan.GetComponent<HumanoidAppearanceComponent>(SPlayer)));
        });
        await RunTicks(10);
        await Server.WaitAssertion(() =>
        {
            var body = SEntMan.GetComponent<BodyComponent>(SPlayer);
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<HumanoidAppearanceComponent>(SPlayer).BodyRig, Is.Null);
                Assert.That(SEntMan.EntityExists(tail), Is.True, "The limbs stay.");
                Assert.That(body.LegEntities, Does.Not.Contain(tail));
                Assert.That(body.RequiredLegs, Is.EqualTo(legs ? 2 : 0));
                Assert.That(hands.TryGetHand(SPlayer, "body_part_slot_tail", out _), Is.False);
                Assert.That(SEntMan.System<InventorySystem>().HasSlot(SPlayer, slot), Is.False);
                Assert.That(bodies.GetBodyChildren(SPlayer).Any(part => SEntMan.HasComponent<BodyRigSocketsComponent>(part.Id)), Is.False);
                Assert.That(SEntMan.HasComponent<BodyRigLimbsComponent>(SPlayer), Is.False);
                Assert.That(SEntMan.System<StandingStateSystem>().IsDown(SPlayer), Is.False, "It doesn't fall for good.");
            });
        });
    }

    /// <summary>Every species gives a body the server would accept, whatever its own art looks like.</summary>
    [Test]
    public async Task EverySpeciesTemplateIsValid()
    {
        var client = CEntMan.System<ClientBodyRigSystem>();
        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var species in Client.ProtoMan.EnumeratePrototypes<SpeciesPrototype>())
                {
                    foreach (var sex in species.Sexes)
                    {
                        var rig = client.Template(species.ID, sex);
                        Assert.That(rig, Is.Not.Null, species.ID);
                        Assert.That(BodyRigRules.Validate(rig, BodyRigRules.Limits.Default), Is.Null, $"{species.ID} {sex}");
                    }
                }
            });
        });
    }
}

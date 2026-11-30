using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Disposal.Unit;
using Content.Server.Station.Systems;
using Content.Server._WG.BodyRig;
using Content.Server._WG.Synthetics;
using Content.Shared.Armor;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle;
using Content.Shared.Cuffs;
using Content.Shared.Cuffs.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Disposal.Components;
using Content.Shared.Disposal.Unit;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Preferences;
using Content.Shared.Rejuvenate;
using Content.Shared._Onyx.Wounds;
using Content.Shared._WG.Biotype;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.Synthetics;
using Content.Shared._WG.Wolfmed.Armor;
using Content.Shared._WG.Wolfmed.Wounds;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using System.Linq;
using ClientBodyRigSystem = Content.Client._WG.BodyRig.BodyRigSystem;
using ServerBodyRigSystem = Content.Server._WG.BodyRig.BodyRigSystem;

namespace Content.IntegrationTests.Tests._WG.BodyRig;

/// <summary>Systems made for a body of two arms and two legs, on custom bodies that are something else.</summary>
[TestOf(typeof(ServerBodyRigSystem))]
public sealed class BodyRigOddBodiesTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private BodyRigData _human = default!;
    private SharedBodySystem _bodies = default!;

    public override async Task Setup()
    {
        await base.Setup();
        _bodies = SEntMan.System<SharedBodySystem>();
        await Client.WaitPost(() => _human = CEntMan.System<ClientBodyRigSystem>().Template("Human", Sex.Male)!);
        Assert.That(_human, Is.Not.Null, "The client couldn't read the human art.");
    }

    private void Fit(BodyRigData rig)
    {
        var humanoid = SEntMan.GetComponent<HumanoidAppearanceComponent>(SPlayer);
        humanoid.BodyRig = ServerBodyRigSystem.Hash(rig);
        SEntMan.Dirty(SPlayer, humanoid);
        SEntMan.System<ServerBodyRigSystem>().FitLimbs(SPlayer, humanoid.BodyRig, rig);
    }

    /// <summary>The human with another part like one of its own, on it.</summary>
    private static int Add(BodyRigData rig, BodyRigKind kind, int parent)
    {
        rig.Parts.Add(new BodyRigPart
        {
            Name = $"{kind} {rig.Parts.Count}",
            Kind = kind,
            Parent = parent,
            Pixels = (byte[]) rig.Parts[0].Pixels.Clone(),
        });

        return rig.Parts.Count - 1;
    }

    /// <summary>The human without its arms and hands.</summary>
    private BodyRigData Armless()
    {
        var rig = _human.Clone();
        for (var i = rig.Parts.Count - 1; i >= 0; i--)
        {
            if (rig.Parts[i].Kind is not (BodyRigKind.Arm or BodyRigKind.Hand))
                continue;

            rig.Parts.RemoveAt(i);
            foreach (var part in rig.Parts.Where(part => part.Parent > i))
            {
                part.Parent--;
            }
        }

        Assert.That(BodyRigRules.Validate(rig.Clone(), BodyRigRules.Limits.Default), Is.Null);
        return rig;
    }

    private float Sprint => SEntMan.GetComponent<MovementSpeedModifierComponent>(SPlayer).CurrentSprintSpeed;

    private EntityUid Only(BodyPartType type) => _bodies.GetBodyChildrenOfType(SPlayer, type).Single().Id;

    /// <summary>Feet a custom body never had don't slow it; one it loses does, until it is back.</summary>
    [Test]
    public async Task OnlyLostFeetSlow()
    {
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<MovementSpeedModifierSystem>().RefreshMovementSpeedModifiers(SPlayer);
            var full = Sprint;

            var footless = _human.Clone();
            footless.Parts.RemoveAll(p => p.Kind == BodyRigKind.Foot);
            Fit(footless);
            Assert.That(Sprint, Is.EqualTo(full).Within(0.01f), "Without feet.");

            var four = _human.Clone();
            foreach (var leg in _human.Parts.Where(p => p.Kind == BodyRigKind.Leg))
            {
                four.Parts.Add(leg.Clone());
                var foot = _human.Parts.First(p => p.Kind == BodyRigKind.Foot && p.Side == leg.Side).Clone();
                foot.Parent = four.Parts.Count - 1;
                four.Parts.Add(foot);
            }

            Fit(four);
            Assert.That(Sprint, Is.EqualTo(full).Within(0.01f), "On four legs.");

            SEntMan.DeleteEntity(_bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Foot).First().Id);
            Assert.That(Sprint, Is.LessThan(full), "With a foot lost.");

            SEntMan.EventBus.RaiseLocalEvent(SPlayer, new RejuvenateEvent());
            Assert.That(Sprint, Is.EqualTo(full).Within(0.01f), "Rejuvenated.");
        });
    }

    /// <summary>Rejuvenation leaves the hands of arms that hang from elsewhere, and what they hold, and restores lost ones.</summary>
    [TestCase(BodyRigKind.Segment)]
    [TestCase(BodyRigKind.Tail)]
    public async Task RejuvenationKeepsHands(BodyRigKind kind)
    {
        await Server.WaitAssertion(() =>
        {
            var rig = _human.Clone();
            var on = Add(rig, kind, 0);
            foreach (var arm in rig.Parts.Where(p => p.Kind == BodyRigKind.Arm))
            {
                arm.Parent = on;
            }

            Fit(rig);
            var hands = SEntMan.GetComponent<HandsComponent>(SPlayer);
            Assert.That(hands.Count, Is.EqualTo(2));
            var item = SEntMan.SpawnEntity("Crowbar", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            var held = SEntMan.System<SharedHandsSystem>();
            Assert.That(held.TryPickupAnyHand(SPlayer, item), Is.True);
            var parts = _bodies.GetBodyChildren(SPlayer).Select(p => p.Id).ToList();

            SEntMan.EventBus.RaiseLocalEvent(SPlayer, new RejuvenateEvent());
            Assert.Multiple(() =>
            {
                Assert.That(hands.Count, Is.EqualTo(2));
                Assert.That(held.IsHolding(SPlayer, item), Is.True);
                Assert.That(_bodies.GetBodyChildren(SPlayer).Select(p => p.Id), Is.EquivalentTo(parts), "An intact body was changed.");
            });

            SEntMan.DeleteEntity(_bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Arm).First().Id);
            Assert.That(hands.Count, Is.EqualTo(1));
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, new RejuvenateEvent());
            Assert.Multiple(() =>
            {
                Assert.That(hands.Count, Is.EqualTo(2), "A lost arm's hand.");
                Assert.That(_bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Arm).Select(a => _bodies.GetParentPartOrNull(a.Id)),
                    Is.All.EqualTo(_bodies.GetBodyChildrenOfType(SPlayer, kind == BodyRigKind.Tail ? BodyPartType.Tail : BodyPartType.Segment).Single().Id));
            });
        });
    }

    /// <summary>A body with no hands buckles itself in and out and leaves disposal units; a fully cuffed one doesn't buckle.</summary>
    [Test]
    public async Task HandlessGetOnAndOut()
    {
        var buckle = SEntMan.System<SharedBuckleSystem>();
        EntityUid chair = default;
        await Server.WaitAssertion(() =>
        {
            chair = SEntMan.SpawnEntity("Chair", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            var cuffs = SEntMan.SpawnEntity("Handcuffs", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            var cuffable = SEntMan.System<SharedCuffableSystem>();
            Assert.That(cuffable.TryAddNewCuffs(SPlayer, SPlayer, cuffs), Is.True);
            Assert.That(buckle.TryBuckle(SPlayer, SPlayer, chair), Is.False, "Cuffed.");
            cuffable.Uncuff(SPlayer, SPlayer, cuffs);

            Fit(Armless());
            Assert.That(SEntMan.GetComponent<HandsComponent>(SPlayer).Count, Is.Zero);
            Assert.That(buckle.TryBuckle(SPlayer, SPlayer, chair), Is.True);
        });

        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(buckle.TryUnbuckle(SPlayer, SPlayer), Is.True);

            SEntMan.DeleteEntity(chair);
            var unit = SEntMan.SpawnEntity("DisposalUnit", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            var comp = SEntMan.GetComponent<DisposalUnitComponent>(unit);
            var containers = SEntMan.System<SharedContainerSystem>();
            Assert.That(containers.Insert(SPlayer, comp.Container), Is.True);

            var move = new ContainerRelayMovementEntityEvent(SPlayer);
            SEntMan.EventBus.RaiseLocalEvent(unit, ref move);
            Assert.That(comp.Container.ContainedEntities, Is.Empty);
        });
    }

    /// <summary>Armour for the torso protects a tail and a segment; a helmet doesn't.</summary>
    [Test]
    public async Task TorsoArmorCoversTailsAndSegments()
    {
        await Server.WaitAssertion(() =>
        {
            var prototypes = Server.ResolveDependency<IPrototypeManager>();
            ArmorComponent Armor(string id)
            {
                Assert.That(prototypes.Index<EntityPrototype>(id).TryComp(out ArmorComponent? armor, SEntMan.ComponentFactory), Is.True);
                return armor!;
            }

            foreach (var type in new[] { BodyPartType.Tail, BodyPartType.Segment })
            {
                Assert.That(WolfmedPartArmorSystem.Covers(Armor("ClothingOuterArmorBasic"), type, BodyPartSymmetry.None), Is.True);
                Assert.That(WolfmedPartArmorSystem.Covers(Armor("ClothingHeadHelmetBasic"), type, BodyPartSymmetry.None), Is.False);
            }
        });
    }

    /// <summary>A tail is cut off rather than destroyed, and an artery in it or in a segment can be tied off, unless the head is on it.</summary>
    [Test]
    public async Task TailsComeOffAndAreTied()
    {
        await Server.WaitAssertion(() =>
        {
            var rig = _human.Clone();
            Add(rig, BodyRigKind.Tail, 0);
            var segment = Add(rig, BodyRigKind.Segment, 0);
            Fit(rig);

            var traits = SEntMan.System<WolfmedWoundTraitSystem>();
            var wounds = SEntMan.System<WoundSystem>();
            bool Ties(EntityUid part)
            {
                wounds.CreateOrMergeWound(part, "WGWolfmedArterialBleedWound", 30);
                return wounds.GetWounds(part).Where(w => w.Comp.Prototype == "WGWolfmedArterialBleedWound")
                    .All(w => traits.CanTourniquet(w.Owner, part));
            }

            Assert.That(Ties(Only(BodyPartType.Tail)), Is.True);
            Assert.That(Ties(Only(BodyPartType.Segment)), Is.True);

            rig = rig.Clone();
            rig.Parts[rig.Parts.FindIndex(p => p.Kind == BodyRigKind.Head)].Parent = segment;
            Fit(rig);
            Assert.That(Ties(Only(BodyPartType.Segment)), Is.False, "It can't be tied like a neck.");

            var tail = Only(BodyPartType.Tail);
            var slash = new DamageSpecifier(Server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>("Slash"), 30);
            var attacker = SEntMan.SpawnEntity("MobHuman", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            for (var i = 0; i < 20 && _bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Tail).Any(); i++)
            {
                SEntMan.System<WoundDamageRoutingSystem>().TryApplyPartDamage(SPlayer, tail, slash, attacker, ignoreResistances: true);
            }

            Assert.That(_bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Tail), Is.Empty);
            Assert.That(SEntMan.EntityExists(tail) && !SEntMan.IsQueuedForDeletion(tail), Is.True, "The tail was destroyed.");
        });
    }

    /// <summary>Who loses all hands in cuffs loses the cuffs too, and is no longer held by them.</summary>
    [Test]
    public async Task LostHandsFreeFromCuffs()
    {
        await Server.WaitAssertion(() =>
        {
            var cuffs = SEntMan.SpawnEntity("Handcuffs", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            Assert.That(SEntMan.System<SharedCuffableSystem>().TryAddNewCuffs(SPlayer, SPlayer, cuffs), Is.True);
            var cuffable = SEntMan.GetComponent<CuffableComponent>(SPlayer);
            Assert.That(cuffable.CanStillInteract, Is.False);

            foreach (var (arm, _) in _bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Arm).ToList())
            {
                SEntMan.DeleteEntity(arm);
            }

            Assert.That(SEntMan.GetComponent<HandsComponent>(SPlayer).Count, Is.Zero);
            Assert.That(cuffable.CuffedHandCount, Is.Zero);
            Assert.That(cuffable.CanStillInteract, Is.True);
        });
    }

    /// <summary>A custom body without hands or feet takes no gloves or shoes, but what is put on it by force.</summary>
    [Test]
    public async Task NoGlovesWithoutHands()
    {
        await Server.WaitAssertion(() =>
        {
            var inventory = SEntMan.System<InventorySystem>();
            var at = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            var gloves = SEntMan.SpawnEntity("ClothingHandsGlovesColorBlack", at);
            var shoes = SEntMan.SpawnEntity("ClothingShoesColorBlack", at);
            bool Fits(EntityUid item, string slot)
            {
                foreach (var worn in new[] { "gloves", "shoes" })
                {
                    inventory.TryUnequip(SPlayer, worn, true, true);
                }

                return inventory.CanEquip(SPlayer, SPlayer, item, slot, out _);
            }

            Fit(_human.Clone());
            Assert.That(Fits(gloves, "gloves"), Is.True);
            Assert.That(Fits(shoes, "shoes"), Is.True);

            Fit(Armless());
            Assert.That(Fits(gloves, "gloves"), Is.False);
            Assert.That(Fits(shoes, "shoes"), Is.True);

            var footless = _human.Clone();
            footless.Parts.RemoveAll(p => p.Kind == BodyRigKind.Foot);
            Fit(footless);
            Assert.That(Fits(gloves, "gloves"), Is.True);
            Assert.That(Fits(shoes, "shoes"), Is.False);

            // A modsuit's boots have to go on for it to seal.
            Assert.That(inventory.TryEquip(SPlayer, shoes, "shoes", silent: true, force: true), Is.True);
        });
    }

    /// <summary>On low power an arm that hangs from another has power through it, and only its own hand works.</summary>
    [Test]
    public async Task LowPowerReachesAnArmOnAnArm()
    {
        await Server.WaitAssertion(() =>
        {
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Human").WithBiotype(WGBiotype.Synthetic);
            var mob = SEntMan.System<StationSpawningSystem>()
                .SpawnPlayerMob(SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates, job: null, profile, station: null);

            // A second left arm, on the first, with a hand of its own.
            var rig = _human.Clone();
            var upper = rig.Parts.FindIndex(p => p is { Kind: BodyRigKind.Arm, Side: BodyRigSide.Left });
            var hand = rig.Parts.First(p => p is { Kind: BodyRigKind.Hand, Side: BodyRigSide.Left }).Clone();
            var lower = rig.Parts[upper].Clone();
            lower.Name = "Second arm";
            lower.Parent = upper;
            rig.Parts.Add(lower);
            hand.Name = "Second hand";
            hand.Parent = rig.Parts.Count - 1;
            rig.Parts.Add(hand);

            var rigs = SEntMan.System<ServerBodyRigSystem>();
            var humanoid = SEntMan.GetComponent<HumanoidAppearanceComponent>(mob);
            humanoid.BodyRig = ServerBodyRigSystem.Hash(rig);
            rigs.FitLimbs(mob, humanoid.BodyRig, rig);
            var limbs = SEntMan.GetComponent<BodyRigLimbsComponent>(mob);
            var hands = SEntMan.GetComponent<HandsComponent>(mob);
            var (a, b, c) = (limbs.Shows[upper],
                limbs.Shows[rig.Parts.Count - 2],
                limbs.Shows[rig.Parts.FindIndex(p => p is { Kind: BodyRigKind.Arm, Side: BodyRigSide.Right })]);
            var names = hands.Hands.Keys.ToList();
            Assert.That(names, Has.Count.EqualTo(3));
            string HandOn(EntityUid arm) => SharedBodySystem.GetPartSlotContainerId(_bodies.GetBodyChildrenOfType(mob, BodyPartType.Hand)
                .Single(h => _bodies.GetParentPartOrNull(h.Id) == arm).Component.ParentSlot!.Value.Id);
            var (ha, hb, hc) = (HandOn(a), HandOn(b), HandOn(c));

            // The arm of the hand in use is kept, though another is first on its side.
            var system = SEntMan.System<WGLowPowerSystem>();
            SEntMan.System<SharedHandsSystem>().SetActiveHand(mob, hands.Hands[hb]);
            Assert.That(system.SetLowPower(mob, true), Is.True);
            var low = SEntMan.GetComponent<WGLowPowerComponent>(mob);
            Assert.That(low.PoweredArm, Is.EqualTo(b));
            Assert.That(hands.Hands.Keys, Is.EquivalentTo(new[] { hb }));

            void Switch(EntityUid arm, string works)
            {
                low.NextSwitch = default;
                Assert.That(system.TrySwitchArm(mob, arm), Is.True);
                Assert.That(hands.Hands.Keys, Is.EquivalentTo(new[] { works }));
            }

            Switch(c, hc);
            Switch(b, hb);
            Switch(a, ha);
            Switch(b, hb);
            system.SetLowPower(mob, false);
            Assert.That(hands.Hands.Keys, Is.EquivalentTo(names));
            SEntMan.DeleteEntity(mob);
        });
    }
}

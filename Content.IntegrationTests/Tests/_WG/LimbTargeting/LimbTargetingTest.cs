using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Medical;
using Content.Shared._Onyx.Wounds;
using Content.Shared._Shitmed.Targeting;
using Content.Shared._WG.BodyRig;
using Content.Shared._WG.LimbTargeting;
using Content.Shared._WG.Wolfmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Humanoid;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using ClientBodyRigSystem = Content.Client._WG.BodyRig.BodyRigSystem;
using ServerBodyRigSystem = Content.Server._WG.BodyRig.BodyRigSystem;

namespace Content.IntegrationTests.Tests._WG.LimbTargeting;

/// <summary>
/// A body with two legs a side and a tail: aiming at a zone hits any of its limbs, or the one picked; treatments go to
/// the limb they are for, and the analyzer and the status doll tell the limbs apart.
/// </summary>
[TestOf(typeof(WGLimbTargeting))]
public sealed class LimbTargetingTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private WoundTargetResolver _targets = default!;
    private SharedBodySystem _bodies = default!;
    private WoundDamageRoutingSystem _routing = default!;

    /// <summary>The player's legs on the left, then its tail.</summary>
    private EntityUid _first;
    private EntityUid _second;
    private EntityUid _tail;

    public override async Task Setup()
    {
        await base.Setup();
        _targets = SEntMan.System<WoundTargetResolver>();
        _bodies = SEntMan.System<SharedBodySystem>();
        _routing = SEntMan.System<WoundDamageRoutingSystem>();
        var server = SEntMan.System<ServerBodyRigSystem>();
        var client = CEntMan.System<ClientBodyRigSystem>();

        BodyRigData human = default!;
        await Client.WaitPost(() => human = client.Template("Human", Sex.Male)!);
        Assert.That(human, Is.Not.Null, "The client couldn't read the human art.");
        var rig = human.Clone();
        foreach (var side in new[] { BodyRigSide.Left, BodyRigSide.Right })
        {
            var leg = rig.Parts.First(p => p.Kind == BodyRigKind.Leg && p.Side == side);
            leg.Name = $"front {side} leg";
            var rear = leg.Clone();
            rear.Name = $"rear [bold]{side} leg";
            rig.Parts.Add(rear);
        }

        var tail = rig.Parts[4].Clone();
        tail.Kind = BodyRigKind.Tail;
        tail.Side = BodyRigSide.Middle;
        tail.Name = "tail";
        rig.Parts.Add(tail);
        Assert.That(BodyRigRules.Validate(rig, BodyRigRules.Limits.Default), Is.Null);

        await Server.WaitAssertion(() =>
        {
            server.FitLimbs(SPlayer, ServerBodyRigSystem.Hash(rig), rig);
            var legs = _targets.GetLimbs(SPlayer, TargetBodyPart.LeftLeg);
            Assert.That(legs, Has.Count.EqualTo(2));
            (_first, _second) = (legs[0], legs[1]);
            _tail = _bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Tail).Single().Id;
        });
    }

    private void Hurt(EntityUid part, string type, float amount)
    {
        var damage = new DamageSpecifier(Server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>(type), amount);
        Assert.That(_routing.TryApplyPartDamage(SPlayer, part, damage, ignoreResistances: true), Is.True);
    }

    private TargetingComponent Aim(TargetBodyPart zone, byte limb = 0)
    {
        var targeting = SEntMan.GetComponent<TargetingComponent>(SPlayer);
        targeting.Target = zone;
        targeting.Limb = limb;
        return targeting;
    }

    /// <summary>A limb drawn as a speck beside a large one takes a quarter of the hits on their zone.</summary>
    [Test]
    public async Task TinyLimbsAreHit()
    {
        await Server.WaitAssertion(() =>
        {
            SEntMan.GetComponent<WGLimbComponent>(_first).Size = 1;
            SEntMan.GetComponent<WGLimbComponent>(_second).Size = 5000;
            var hits = 0;
            for (var i = 0; i < 2000; i++)
            {
                Assert.That(_targets.TryResolve(SPlayer, TargetBodyPart.LeftLeg, null, out var part), Is.True);
                if (part == _first)
                    hits++;
            }

            Assert.That(hits, Is.InRange(380, 620));
        });
    }

    [Test]
    public async Task AimReachesEveryLimb()
    {
        await Server.WaitAssertion(() =>
        {
            var torso = _bodies.GetBodyChildrenOfType(SPlayer, BodyPartType.Torso).Single().Id;
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(_first).EntityName, Is.EqualTo("front Left leg"));
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(_second).EntityName, Is.EqualTo("rear boldLeft leg"),
                    "A name can't carry markup.");
                Assert.That(_targets.GetLimbs(SPlayer, TargetBodyPart.Groin), Is.EqualTo(new[] { _tail, torso }));
                Assert.That(_targets.GetMatchingParts(SPlayer, TargetBodyPart.All), Does.Contain(_tail));
            });

            HashSet<EntityUid> Hits(TargetBodyPart zone, byte limb)
            {
                var hit = new HashSet<EntityUid>();
                for (var i = 0; i < 200; i++)
                {
                    Assert.That(_targets.TryResolve(SPlayer, zone, null, out var part, limb), Is.True);
                    hit.Add(part);
                }

                return hit;
            }

            Assert.Multiple(() =>
            {
                Assert.That(Hits(TargetBodyPart.LeftLeg, 0), Is.EquivalentTo(new[] { _first, _second }), "Aiming at any limb hits each of them.");
                Assert.That(Hits(TargetBodyPart.LeftLeg, 1), Is.EquivalentTo(new[] { _first }));
                Assert.That(Hits(TargetBodyPart.LeftLeg, 2), Is.EquivalentTo(new[] { _second }));
                Assert.That(Hits(TargetBodyPart.LeftLeg, 4), Is.EquivalentTo(new[] { _second }), "A number it lacks is the last it has.");
                Assert.That(Hits(TargetBodyPart.Groin, 0), Is.EquivalentTo(new[] { _tail, torso }));
                Assert.That(Hits(TargetBodyPart.Groin, 1), Is.EquivalentTo(new[] { _tail }));
                Assert.That(Hits(TargetBodyPart.Torso, 0), Is.EquivalentTo(new[] { torso }));
            });

            // A hit named by zone follows the attacker's pick, and one pinned to a limb, as surgery's are, ignores it.
            var damageable = SEntMan.System<DamageableSystem>();
            var blunt = new DamageSpecifier(Server.ResolveDependency<IPrototypeManager>().Index<DamageTypePrototype>("Blunt"), 4);
            FixedHit(2, null, _second);
            FixedHit(2, _first, _first);

            void FixedHit(byte limb, EntityUid? exact, EntityUid expected)
            {
                Aim(TargetBodyPart.LeftLeg, limb);
                var before = SEntMan.GetComponent<DamageableComponent>(expected).TotalDamage;
                _targets.Exact = exact;
                damageable.TryChangeDamage(SPlayer, blunt, true, origin: SPlayer, targetPart: TargetBodyPart.LeftLeg);
                _targets.Exact = null;
                Assert.That(SEntMan.GetComponent<DamageableComponent>(expected).TotalDamage, Is.GreaterThan(before));
            }
        });
    }

    [Test]
    public async Task TreatmentsFindTheirLimb()
    {
        await Server.WaitAssertion(() =>
        {
            Hurt(_first, "Blunt", 4);
            Hurt(_second, "Blunt", 9);

            EntityUid Resolve(byte limb, Func<EntityUid, bool> canTreat)
            {
                Aim(TargetBodyPart.LeftLeg, limb);
                Assert.That(_targets.TryResolveTreatment(SPlayer, SPlayer, canTreat, out var part), Is.True);
                return part;
            }

            Assert.Multiple(() =>
            {
                Assert.That(Resolve(0, null), Is.EqualTo(_second), "Any is the worst hurt.");
                Assert.That(Resolve(0, limb => limb == _first), Is.EqualTo(_first), "of those the item can treat,");
                Assert.That(Resolve(0, _ => false), Is.EqualTo(_first), "or the zone's own when it can treat none.");
                Assert.That(Resolve(1, null), Is.EqualTo(_first), "A pick is kept.");
                Assert.That(Resolve(2, limb => limb == _first), Is.EqualTo(_second), "A pick is kept even if it can't be treated.");
            });

            var damage = SEntMan.GetComponent<TargetingComponent>(SPlayer).BodyStatus;
            Assert.That(damage[TargetBodyPart.LeftLeg], Is.EqualTo(_bodies.GetBodyPartStatus(SPlayer)[TargetBodyPart.LeftLeg]),
                "The status doll shows the worst of the limbs, also after a hit on the other.");
        });
    }

    [Test]
    public async Task AnalyzerListsEveryLimb()
    {
        await Server.WaitAssertion(() =>
        {
            Hurt(_first, "Slash", 8);
            Hurt(_second, "Slash", 12);
            Hurt(_tail, "Slash", 10);

            var scan = SEntMan.System<HealthAnalyzerSystem>().BuildWoundDiagnostics(SPlayer)!;
            Assert.That(scan.Limbs, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(scan.Tailed, Is.True);
                Assert.That(scan.Parts.ContainsKey(TargetBodyPart.LeftLeg), Is.True);
                Assert.That(scan.Parts.ContainsKey(TargetBodyPart.Groin), Is.False);
                Assert.That(scan.Limbs!.Where(l => l.Zone == TargetBodyPart.LeftLeg).Select(l => (l.Limb, l.Name)),
                    Is.EqualTo(new[] { ((byte) 1, "front Left leg"), ((byte) 2, "rear boldLeft leg") }));
                Assert.That(scan.Limbs!.Single(l => l.Zone == TargetBodyPart.Groin).Name, Is.EqualTo("tail"));
                Assert.That(scan.Limbs!.All(l => l.Diagnostic.HasFindings), Is.True);
            });
        });
    }

    /// <summary>The pick goes by the network event, and choosing another zone drops it.</summary>
    [Test]
    public async Task PickIsSentAndReset()
    {
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(
            new Content.Shared._Shitmed.Targeting.Events.TargetChangeEvent(CEntMan.GetNetEntity(CPlayer), TargetBodyPart.LeftLeg)));
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new WGTargetLimbEvent(2)));
        await RunTicks(10);
        var targeting = SEntMan.GetComponent<TargetingComponent>(SPlayer);
        Assert.That((targeting.Target, targeting.Limb), Is.EqualTo((TargetBodyPart.LeftLeg, (byte) 2)));
        Assert.That(CEntMan.GetComponent<TargetingComponent>(CPlayer).Limb, Is.EqualTo(2));

        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new WGTargetLimbEvent(200)));
        await RunTicks(10);
        Assert.That(targeting.Limb, Is.EqualTo(2), "A number no body can have is refused.");

        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(
            new Content.Shared._Shitmed.Targeting.Events.TargetChangeEvent(CEntMan.GetNetEntity(CPlayer), TargetBodyPart.Head)));
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new WGTargetLimbEvent(1)));
        await RunTicks(10);
        Assert.That(targeting.Limb, Is.Zero, "The head holds only one.");
    }
}

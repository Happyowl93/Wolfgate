using System.Collections.Generic;
using Content.IntegrationTests.Pair;
using Content.Server.NPC.Systems;
using Content.Shared._Shitmed.Targeting;
using Content.Shared._WG.MeleeCombat;
using Content.Shared._WG.Wolfmed.Wounds;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Standing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._WG.MeleeCombat;

/// <summary>Checks guard, parry, windups, modes, feints, baits, binds and clashes resolve as tuned.</summary>
[TestFixture]
public sealed class WGMeleeCombatTest
{
    private const string Knife = "CombatKnife";

    /// <summary>Two humans a tile apart, facing each other, in combat mode. The attacker stands south.</summary>
    private sealed class Rig
    {
        public required IEntityManager Entities;
        public required IGameTiming Timing;
        public required WGMeleeCombatSystem Combat;
        public required MapCoordinates Coords;
        public EntityUid Attacker;
        public EntityUid Defender;
        public EntityUid AttackerKnife;

        public WGMeleeCombatantComponent Att => Entities.GetComponent<WGMeleeCombatantComponent>(Attacker);
        public WGMeleeCombatantComponent Def => Entities.GetComponent<WGMeleeCombatantComponent>(Defender);
        public MeleeWeaponComponent KnifeMelee => Entities.GetComponent<MeleeWeaponComponent>(AttackerKnife);
        public float Stamina(EntityUid uid) => Entities.GetComponent<StaminaComponent>(uid).StaminaDamage;
        public FixedPoint2 Total(EntityUid uid) => Entities.GetComponent<DamageableComponent>(uid).TotalDamage;
        public TimeSpan Now => Timing.CurTime;
    }

    private static async Task<Rig> Setup(TestPair pair, bool defenderArmed = false, string defender = "MobHuman")
    {
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        Rig rig = null!;

        await server.WaitAssertion(() =>
        {
            entities.System<SharedMapSystem>().CreateMap(out var mapId);
            rig = new Rig
            {
                Entities = entities,
                Timing = server.ResolveDependency<IGameTiming>(),
                Combat = entities.System<WGMeleeCombatSystem>(),
                Coords = new MapCoordinates(0, 0, mapId),
            };

            var transform = entities.System<SharedTransformSystem>();
            var hands = entities.System<SharedHandsSystem>();
            var combatMode = entities.System<SharedCombatModeSystem>();

            rig.Defender = entities.Spawn(defender, rig.Coords);
            rig.Attacker = entities.Spawn("MobHuman", new MapCoordinates(0, -1, mapId));
            // Rotation 0 faces south: the defender faces the attacker, who turns north to face back.
            transform.SetWorldRotation(rig.Defender, Angle.Zero);
            transform.SetWorldRotation(rig.Attacker, new Angle(Math.PI));

            rig.AttackerKnife = entities.Spawn(Knife, rig.Coords);
            Assert.That(hands.TryPickup(rig.Attacker, rig.AttackerKnife, checkActionBlocker: false, animate: false));
            if (defenderArmed)
            {
                var knife = entities.Spawn(Knife, rig.Coords);
                Assert.That(hands.TryPickup(rig.Defender, knife, checkActionBlocker: false, animate: false));
            }

            combatMode.SetInCombatMode(rig.Attacker, true);
            combatMode.SetInCombatMode(rig.Defender, true);
        });

        await server.WaitRunTicks(5);
        return rig;
    }

    [Test]
    public async Task ParryOpensOnlyInsideTheWindow()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair);

        await pair.Server.WaitAssertion(() =>
        {
            var combat = rig.Combat;
            Assert.That(combat.TryRaiseGuard((rig.Defender, rig.Def)), "A fighter in combat mode raises guard.");
            Assert.That(rig.Def.ParryWindowEnd, Is.GreaterThan(rig.Now), "A fresh guard opens a parry window.");

            var attackerStamina = rig.Stamina(rig.Attacker);
            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, false), "A light blow in the window is parried.");
            Assert.That(combat.IsExposed(rig.Attacker), "A parried attacker is exposed.");
            Assert.That(combat.IsAttackLocked(rig.Attacker), "A parried attacker can't attack for a moment.");
            Assert.That(rig.Stamina(rig.Attacker), Is.GreaterThan(attackerStamina), "A parry winds the attacker.");
            Assert.That(rig.Def.RiposteUntil, Is.GreaterThan(rig.Now), "The defender's next blow is a riposte.");
            Assert.That(rig.Def.ParryWindowEnd, Is.EqualTo(rig.Now), "A parry spends its window.");

            // The window's end is exclusive: a blow at that instant is only guarded.
            rig.Entities.RemoveComponent<WGMeleeStatusComponent>(rig.Attacker);
            rig.Def.BindReadyAt = rig.Now + TimeSpan.FromMinutes(1);
            var defenderStamina = rig.Stamina(rig.Defender);
            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, false), "The guard still stops the blow.");
            Assert.That(combat.IsExposed(rig.Attacker), Is.False, "A guarded blow isn't a parry.");
            Assert.That(rig.Stamina(rig.Defender), Is.GreaterThan(defenderStamina), "Guarding costs the defender stamina.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ItemsAdjustTheirHoldersNumbers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair);

        await pair.Server.WaitAssertion(() =>
        {
            var combat = rig.Combat;
            var baseCost = combat.Stat(rig.Attacker, rig.AttackerKnife, WGMeleeStat.LightStaminaCost);
            var baseArc = combat.Stat(rig.Attacker, rig.AttackerKnife, WGMeleeStat.GuardArc);

            var knife = rig.Entities.AddComponent<WGMeleeStatModifiersComponent>(rig.AttackerKnife);
            knife.Multiply[WGMeleeStat.LightStaminaCost] = 2f;
            knife.Add[WGMeleeStat.LightStaminaCost] = 1f;
            Assert.That(combat.Stat(rig.Attacker, rig.AttackerKnife, WGMeleeStat.LightStaminaCost), Is.EqualTo(baseCost * 2f + 1f).Within(0.001f),
                "The swung weapon multiplies, then adds.");

            var buckler = rig.Entities.Spawn(Knife, rig.Coords);
            Assert.That(rig.Entities.System<SharedHandsSystem>().TryPickupAnyHand(rig.Attacker, buckler, checkActionBlocker: false, animate: false));
            var offhand = rig.Entities.AddComponent<WGMeleeStatModifiersComponent>(buckler);
            offhand.Add[WGMeleeStat.GuardArc] = 30f;
            Assert.That(combat.Stat(rig.Attacker, rig.AttackerKnife, WGMeleeStat.GuardArc), Is.EqualTo(baseArc),
                "An off-hand item counts only when it says so.");
            offhand.Offhand = true;
            Assert.That(combat.Stat(rig.Attacker, rig.AttackerKnife, WGMeleeStat.GuardArc), Is.EqualTo(baseArc + 30f).Within(0.001f),
                "An off-hand item adds to its holder's numbers.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GuardBreaksWhenStaminaRunsOut()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair);

        await pair.Server.WaitAssertion(() =>
        {
            var combat = rig.Combat;
            Assert.That(combat.TryRaiseGuard((rig.Defender, rig.Def)));
            rig.Def.ParryWindowEnd = rig.Now;
            rig.Def.BindReadyAt = rig.Now + TimeSpan.FromMinutes(1);
            rig.Entities.System<StaminaSystem>().TakeStaminaDamage(rig.Defender, 95f);

            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, false), Is.False, "A guard without the stamina for the blow gives way.");
            Assert.That(rig.Def.Guarding, Is.False, "A broken guard drops.");
            Assert.That(combat.IsExposed(rig.Defender), "A broken guard leaves the defender exposed.");
            Assert.That(combat.TryRaiseGuard((rig.Defender, rig.Def)), Is.False, "An exposed fighter can't guard.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GuardStopsALightSwingAndHeavyNeedsAWindup()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair);
        var melee = rig.Entities.System<SharedMeleeWeaponSystem>();

        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(rig.Combat.TryRaiseGuard((rig.Defender, rig.Def)));
            rig.Def.ParryWindowEnd = rig.Now;
            rig.Def.BindReadyAt = rig.Now + TimeSpan.FromMinutes(1);

            var damage = rig.Total(rig.Defender);
            var stamina = rig.Stamina(rig.Defender);
            rig.KnifeMelee.NextAttack = rig.Now;
            Assert.That(melee.AttemptLightAttack(rig.Attacker, rig.AttackerKnife, rig.KnifeMelee, rig.Defender), "The swing is made.");
            Assert.That(rig.Total(rig.Defender), Is.EqualTo(damage), "The guard stops the blade.");
            Assert.That(rig.Stamina(rig.Defender), Is.GreaterThan(stamina), "The guard pays in stamina.");

            var coords = rig.Entities.GetComponent<TransformComponent>(rig.Defender).Coordinates;
            var heavy = new HeavyAttackEvent(rig.Entities.GetNetEntity(rig.AttackerKnife),
                new List<NetEntity> { rig.Entities.GetNetEntity(rig.Defender) }, rig.Entities.GetNetCoordinates(coords));
            Assert.That(rig.Combat.CanSwing(rig.Attacker, rig.AttackerKnife, heavy, true), Is.False,
                "A player's heavy blow needs a windup first.");
            Assert.That(rig.Combat.CanSwing(rig.Attacker, rig.AttackerKnife, heavy, false),
                "A heavy blow made by code swings at once.");
            Assert.That(rig.Combat.TryStartWindup(rig.Attacker, rig.AttackerKnife), Is.False,
                "No windup while the swing's cooldown runs.");
            rig.KnifeMelee.NextAttack = rig.Now;
            Assert.That(rig.Combat.TryStartWindup(rig.Attacker, rig.AttackerKnife));
            rig.Att.WindupEnd = rig.Now;
            Assert.That(rig.Combat.CanSwing(rig.Attacker, rig.AttackerKnife, heavy, true), "A finished windup releases the blow.");
            Assert.That(rig.Att.WindupWeapon, Is.Null);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ExposedBodiesTakeMoreDamage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair);
        var melee = rig.Entities.System<SharedMeleeWeaponSystem>();

        await pair.Server.WaitAssertion(() =>
        {
            var start = rig.Total(rig.Defender);
            rig.KnifeMelee.NextAttack = rig.Now;
            Assert.That(melee.AttemptLightAttack(rig.Attacker, rig.AttackerKnife, rig.KnifeMelee, rig.Defender));
            var plain = (rig.Total(rig.Defender) - start).Float();
            Assert.That(plain, Is.GreaterThan(0f), "An unguarded blow lands.");

            rig.Combat.Expose(rig.Defender, null, TimeSpan.FromSeconds(5));
            start = rig.Total(rig.Defender);
            rig.KnifeMelee.NextAttack = rig.Now;
            Assert.That(melee.AttemptLightAttack(rig.Attacker, rig.AttackerKnife, rig.KnifeMelee, rig.Defender));
            var exposed = (rig.Total(rig.Defender) - start).Float();
            Assert.That(exposed, Is.GreaterThan(plain * 1.1f), "An exposed body takes more.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ABlowBreaksAWindup()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair, defenderArmed: true);

        await pair.Server.WaitAssertion(() =>
        {
            var combat = rig.Combat;
            var defenderKnife = combat.HeldWeapon(rig.Defender);
            var stamina = rig.Stamina(rig.Defender);
            // Drawing a weapon starts its swing cooldown; skip it.
            rig.Entities.GetComponent<MeleeWeaponComponent>(defenderKnife).NextAttack = rig.Now;
            Assert.That(combat.TryStartWindup(rig.Defender, defenderKnife), "A fighter winds up.");
            Assert.That(rig.Def.WindupWeapon, Is.EqualTo(defenderKnife));
            Assert.That(rig.Stamina(rig.Defender), Is.EqualTo(stamina + 10f).Within(0.01f), "The windup pays its stamina up front.");

            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, false), Is.False, "A blow on a windup lands.");
            Assert.That(rig.Def.WindupWeapon, Is.Null, "The blow breaks the windup.");
            Assert.That(rig.Stamina(rig.Defender), Is.EqualTo(stamina + 20f).Within(0.01f), "A broken windup winds its fighter.");

            // Past the commit point a jab still lands but no longer stops the heavy.
            rig.Entities.GetComponent<MeleeWeaponComponent>(defenderKnife).NextAttack = rig.Now;
            Assert.That(combat.TryStartWindup(rig.Defender, defenderKnife));
            var duration = rig.Def.WindupEnd - rig.Def.WindupStart;
            rig.Def.WindupStart = rig.Now - duration * 0.6;
            rig.Def.WindupEnd = rig.Def.WindupStart + duration;
            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, false), Is.False, "A blow on a late windup lands.");
            Assert.That(rig.Def.WindupWeapon, Is.EqualTo(defenderKnife), "A committed heavy keeps coming.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ModesConvertDamageAndBiasWounds()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair);
        var melee = rig.Entities.System<SharedMeleeWeaponSystem>();

        await pair.Server.WaitAssertion(() =>
        {
            var slash = melee.GetDamage(rig.AttackerKnife, rig.Attacker, rig.KnifeMelee);
            Assert.That(rig.Combat.CurrentMode(rig.Attacker, rig.AttackerKnife).ID, Is.EqualTo("WGMeleeModeSlash"), "A blade starts on Slash.");
            var examine = rig.Entities.System<ExamineSystemShared>();
            var text = examine.GetExamineText(rig.AttackerKnife, rig.Attacker).ToString();
            Assert.That(text, Does.Contain("Attack mode: Slash").And.Contain("Also: Stab, Sunder."), "Examine names the mode and the others.");
            Assert.That(examine.GetExamineText(rig.Defender, rig.Attacker).ToString(), Does.Not.Contain("Attack mode"), "Bodies don't list fist modes.");

            rig.Combat.CycleMode(rig.Attacker);
            Assert.That(rig.Combat.CurrentMode(rig.Attacker, rig.AttackerKnife).ID, Is.EqualTo("WGMeleeModeStab"));
            Assert.That(examine.GetExamineText(rig.AttackerKnife, rig.Attacker).ToString(), Does.Contain("Attack mode: Stab").And.Contain("Also: Slash, Sunder."));
            var stab = melee.GetDamage(rig.AttackerKnife, rig.Attacker, rig.KnifeMelee);
            Assert.That(stab.DamageDict.GetValueOrDefault("Piercing", FixedPoint2.Zero), Is.GreaterThan(slash.DamageDict.GetValueOrDefault("Piercing", FixedPoint2.Zero)), "Stab turns the edge into a point.");
            Assert.That(stab.DamageDict.GetValueOrDefault("Slash", FixedPoint2.Zero), Is.LessThan(slash.DamageDict.GetValueOrDefault("Slash", FixedPoint2.Zero)));
            Assert.That(stab.GetTotal().Float(), Is.EqualTo(slash.GetTotal().Float() * 0.95f).Within(slash.GetTotal().Float() * 0.02f), "Stab keeps the total, less its multiplier.");

            // A stab marks the blow on the target, so Wolfmed's arterial rule opens more easily this tick.
            var damage = new DamageSpecifier();
            damage.DamageDict["Piercing"] = FixedPoint2.New(5);
            rig.Entities.System<DamageableSystem>().TryChangeDamage(rig.Defender, damage, origin: rig.Attacker, tool: rig.AttackerKnife);

            var attempt = new WolfmedWoundRuleAttemptEvent(rig.Defender, "WGWolfmedArterialBleedWound", FixedPoint2.New(5))
            {
                Rule = "WGWolfmedRuleArterialBleedPiercing",
                Cause = WolfmedWoundCause.Melee,
            };
            rig.Entities.EventBus.RaiseLocalEvent(rig.Defender, ref attempt);
            Assert.That(attempt.MinDamageMultiplier, Is.EqualTo(0.8f).Within(0.001f), "Stab lowers the arterial threshold.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FeintCatchesAnEarlyGuard()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair);

        await pair.Server.WaitAssertion(() =>
        {
            var combat = rig.Combat;
            rig.KnifeMelee.NextAttack = rig.Now;
            Assert.That(combat.TryStartWindup(rig.Attacker, rig.AttackerKnife));
            Assert.That(combat.TryRaiseGuard((rig.Defender, rig.Def)), "The defender guards against the windup.");

            combat.GuardKey(rig.Attacker, true);
            Assert.That(rig.Att.WindupWeapon, Is.Null, "The feint breaks off the windup.");
            Assert.That(combat.IsVulnerable(rig.Defender), "The early guard is caught.");
            Assert.That(rig.Def.ParryWindowEnd, Is.EqualTo(rig.Now), "The caught guard loses its parry.");
            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, false), "A vulnerable guard still stops a blow.");
            Assert.That(combat.IsExposed(rig.Attacker), Is.False, "...but can't parry it.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BaitReadsTheTargetedPart()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair);

        await pair.Server.WaitAssertion(() =>
        {
            var combat = rig.Combat;
            var attackerAim = rig.Entities.GetComponent<TargetingComponent>(rig.Attacker);
            var defenderAim = rig.Entities.GetComponent<TargetingComponent>(rig.Defender);

            // Everyone aims at the torso by default, so it can't be baited.
            var stamina = rig.Stamina(rig.Attacker);
            Assert.That(combat.TryBait(rig.Attacker), Is.False, "A torso bait is refused.");
            Assert.That(rig.Stamina(rig.Attacker), Is.EqualTo(stamina).Within(0.01f), "A refused bait costs nothing.");
            Assert.That(rig.Att.NextBait, Is.LessThanOrEqualTo(rig.Now), "A refused bait keeps its cooldown.");

            attackerAim.Target = TargetBodyPart.Head;
            defenderAim.Target = TargetBodyPart.LeftLeg;
            Assert.That(combat.TryBait(rig.Attacker), Is.False, "Nobody bites at the wrong part.");
            Assert.That(rig.Stamina(rig.Attacker), Is.EqualTo(stamina + 20f).Within(0.01f), "A missed bait costs the baiter.");

            defenderAim.Target = TargetBodyPart.Head;
            rig.Att.NextBait = rig.Now;
            Assert.That(combat.TryBait(rig.Attacker), "The defender aims where the bait is.");
            Assert.That(combat.IsExposed(rig.Defender));
            Assert.That(combat.IsAttackLocked(rig.Defender));

            rig.Entities.GetComponent<WGMeleeStatusComponent>(rig.Defender).ExposedUntil = rig.Now;
            rig.Att.NextBait = rig.Now;
            Assert.That(combat.TryBait(rig.Attacker), "A second bait lands.");
            Assert.That(rig.Entities.System<StandingStateSystem>().IsDown(rig.Defender), "Two baits in a row knock the defender down.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GuardingTheAimedPartBinds()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair);

        await pair.Server.WaitAssertion(() =>
        {
            var combat = rig.Combat;
            Assert.That(combat.TryRaiseGuard((rig.Defender, rig.Def)));
            rig.Def.ParryWindowEnd = rig.Now;
            rig.Entities.GetComponent<TargetingComponent>(rig.Attacker).Target = TargetBodyPart.RightArm;
            rig.Entities.GetComponent<TargetingComponent>(rig.Defender).Target = TargetBodyPart.LeftHand;
            rig.Entities.System<StaminaSystem>().TakeStaminaDamage(rig.Defender, 40f);
            var stamina = rig.Stamina(rig.Defender);

            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, false), "Guarding the aimed region binds.");
            Assert.That(combat.IsAttackLocked(rig.Attacker), "A bound attacker can't attack for a moment.");
            Assert.That(rig.Stamina(rig.Defender), Is.LessThan(stamina), "A bind gives the defender stamina back.");
            Assert.That(rig.Def.BindReadyAt, Is.GreaterThan(rig.Now), "A bind has a cooldown.");

            // A guard held long blocks a matching blow but doesn't bind it.
            rig.Def.BindReadyAt = rig.Now;
            rig.Def.GuardRaisedAt = rig.Now - TimeSpan.FromSeconds(1);
            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, false), "The held guard still stops the blow.");
            Assert.That(rig.Def.BindReadyAt, Is.EqualTo(rig.Now), "Only a fresh guard binds.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HeavyIntoAFreshGuardClashes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair, defenderArmed: true);

        await pair.Server.WaitAssertion(() =>
        {
            var combat = rig.Combat;

            // Equal blades and equal stamina: a draw, both reel. The swing is a released heavy, as in play, and its
            // bonus mustn't tip the clash.
            rig.Att.Releasing = true;
            Assert.That(combat.TryRaiseGuard((rig.Defender, rig.Def)));
            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, true), "A heavy into a fresh guard clashes.");
            Assert.That(combat.IsAttackLocked(rig.Attacker) && combat.IsAttackLocked(rig.Defender), "A drawn clash locks both.");
            Assert.That(combat.IsExposed(rig.Defender), Is.False, "Neither side is disarmed in a draw.");

            // A winded defender loses the clash and the blade.
            var defenderKnife = combat.HeldWeapon(rig.Defender);
            rig.Entities.RemoveComponent<WGMeleeStatusComponent>(rig.Defender);
            combat.LowerGuard(rig.Defender);
            rig.Def.ParryReadyAt = rig.Now;
            rig.Entities.System<StaminaSystem>().TakeStaminaDamage(rig.Defender, 80f);
            Assert.That(combat.TryRaiseGuard((rig.Defender, rig.Def)));
            Assert.That(combat.TryDefend(rig.Attacker, rig.Defender, rig.AttackerKnife, rig.KnifeMelee, true));
            Assert.That(combat.HeldWeapon(rig.Defender), Is.Not.EqualTo(defenderKnife), "The loser's blade is knocked away.");
            Assert.That(combat.IsExposed(rig.Defender), "The disarmed loser is exposed.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NpcsGuardWindupsTheyCanSee()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Setup(pair, defender: "MobSalvager");
        var server = pair.Server;
        var period = rig.Timing.TickPeriod.TotalSeconds;
        int Ticks(double seconds) => (int) Math.Ceiling(seconds / period);

        await server.WaitAssertion(() =>
        {
            // Hold the AI still; the guard reaction only needs the NPC to be one.
            rig.Entities.System<NPCSystem>().SleepNPC(rig.Defender);
            rig.Entities.System<SharedCombatModeSystem>().SetInCombatMode(rig.Defender, true);
            // Facing north, away from the attacker in the south.
            rig.Entities.System<SharedTransformSystem>().SetWorldRotation(rig.Defender, new Angle(Math.PI));
            rig.KnifeMelee.NextAttack = rig.Now;
            Assert.That(rig.Combat.TryStartWindup(rig.Attacker, rig.AttackerKnife));
        });

        await server.WaitRunTicks(Ticks(0.4));
        await server.WaitAssertion(() =>
        {
            Assert.That(rig.Def.Guarding, Is.False, "A windup behind an NPC catches it unguarded.");
            rig.Entities.System<SharedTransformSystem>().SetWorldRotation(rig.Defender, Angle.Zero);
            rig.Combat.CancelWindup((rig.Attacker, rig.Att));
            rig.KnifeMelee.NextAttack = rig.Now;
            Assert.That(rig.Combat.TryStartWindup(rig.Attacker, rig.AttackerKnife));
        });

        await server.WaitRunTicks(Ticks(0.1));
        await server.WaitAssertion(() => Assert.That(rig.Def.Guarding, Is.False, "An NPC takes a moment to react."));

        await server.WaitRunTicks(Ticks(0.3));
        await server.WaitAssertion(() =>
        {
            Assert.That(rig.Def.Guarding, "An NPC facing a windup guards against it.");
            Assert.That(rig.Def.ParryWindowEnd, Is.LessThanOrEqualTo(rig.Def.GuardRaisedAt), "An NPC guards but never parries.");
        });

        await pair.CleanReturnAsync();
    }
}

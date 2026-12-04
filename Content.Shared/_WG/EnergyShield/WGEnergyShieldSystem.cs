using Content.Shared._Mono.ArmorPlate;
using Content.Shared._Mono.PersonalShield;
using Content.Shared._Onyx.Wounds;
using Content.Shared._Shitmed.Targeting;
using Content.Shared._WG.LimbTargeting;
using Content.Shared._WG.Wolfmed.Targeting;
using Content.Shared.Armor;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared._WG.EnergyShield;

/// <summary>
/// Energy shields on top of Mono's personal shield: stops shots, beams and thrown objects from its charge (lasers
/// cost more through the shield's block modifier), lets melee through, collapses to EMP, refuses heavy armour and
/// runs one per body. Mono's system keeps spin-up, regen, power and the visuals.
/// </summary>
public sealed partial class WGEnergyShieldSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private ItemToggleSystem _toggle = default!;
    [Dependency] private MovementSpeedModifierSystem _movementSpeed = default!;
    [Dependency] private SharedArmorPlateSystem _plates = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPersonalShieldSystem _shield = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private WoundTargetResolver _targets = default!;

    private const string OuterSlot = "outerClothing";

    /// <summary>Average reduction across Blunt, Slash, Piercing and Heat at or below which armour is light.</summary>
    public const float LightArmorLimit = 0.2f;

    /// <summary>Average reduction at or below which armour is medium; anything above is heavy.</summary>
    public const float MediumArmorLimit = 0.4f;

    private static readonly string[] ClassTypes = { "Blunt", "Slash", "Piercing", "Heat" };

    /// <summary>Seconds between checks of running fields against the armour under them.</summary>
    private const float ArmorCheckInterval = 0.5f;

    private float _armorCheckAccumulator;
    private readonly List<(EntityUid Body, EntityUid Shield)> _overArmored = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<WGEnergyShieldComponent, ItemToggleActivateAttemptEvent>(OnActivateAttempt);
        SubscribeLocalEvent<WGEnergyShieldComponent, ItemToggledEvent>(OnToggled);
        SubscribeLocalEvent<WGEnergyShieldComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<WGEnergyShieldComponent, GetPersonalShieldStatsEvent>(OnGetStats);
        SubscribeLocalEvent<WGEnergyShieldComponent, EmpPulseEvent>(OnEmp);
        SubscribeLocalEvent<WGEnergyShieldComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<WGEnergyShieldComponent, InventoryRelayedEvent<SelfBeforeGunShotEvent>>(OnWearerShoot);
        SubscribeLocalEvent<ArmorComponent, ArmorExamineEvent>(OnArmorExamine);

        // Ahead of Wolfmed's routing, which takes over the body's damage and cancels the event itself.
        SubscribeLocalEvent<WGEnergyShieldWearerComponent, BeforeDamageChangedEvent>(OnBeforeDamage,
            before: [typeof(WoundDamageRoutingSystem)]);
        SubscribeLocalEvent<WGEnergyShieldWearerComponent, BeforeStaminaDamageEvent>(OnBeforeStamina);
        SubscribeLocalEvent<WGEnergyShieldWearerComponent, DidEquipEvent>(OnWearerEquipped);
        SubscribeLocalEvent<WGEnergyShieldWearerComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    private void OnActivateAttempt(Entity<WGEnergyShieldComponent> ent, ref ItemToggleActivateAttemptEvent args)
    {
        if (args.Cancelled || !_inventory.TryGetContainingEntity(ent.Owner, out var wearer))
            return;

        if (TryComp<WGEnergyShieldWearerComponent>(wearer, out var running) && running.Shield != ent.Owner &&
            Exists(running.Shield))
        {
            args.Cancelled = true;
            args.Popup = Loc.GetString("wg-energy-shield-already-running");
            return;
        }

        if (TryComp<WGEnergyShieldLockoutComponent>(wearer, out var lockout) && lockout.Source != ent.Owner &&
            _timing.CurTime < lockout.Until)
        {
            args.Cancelled = true;
            args.Popup = Loc.GetString("wg-energy-shield-lockout",
                ("seconds", (int) Math.Ceiling((lockout.Until - _timing.CurTime).TotalSeconds)));
            return;
        }

        var worn = GetWornArmorClass(wearer.Value);
        if (worn > ent.Comp.MaxArmorClass)
        {
            args.Cancelled = true;
            args.Popup = Loc.GetString("wg-energy-shield-too-heavy",
                ("worn", ArmorClassName(worn)),
                ("max", ArmorClassName(ent.Comp.MaxArmorClass)));
        }
    }

    private void OnToggled(Entity<WGEnergyShieldComponent> ent, ref ItemToggledEvent args)
    {
        if (args.Activated && _inventory.TryGetContainingEntity(ent.Owner, out var wearer))
        {
            ClearWearer(ent);
            ent.Comp.Wearer = wearer;
            // A marker cleared earlier this tick is still waiting on its deferred removal.
            if (TryComp<WGEnergyShieldWearerComponent>(wearer, out var stale) && !stale.Shield.IsValid())
                RemComp(wearer.Value, stale);
            var marker = EnsureComp<WGEnergyShieldWearerComponent>(wearer.Value);
            marker.Shield = ent.Owner;
            Dirty(wearer.Value, marker);
            Dirty(ent);
            _movementSpeed.RefreshMovementSpeedModifiers(wearer.Value);
            return;
        }

        if (args.Activated)
            return;

        var body = ent.Comp.Wearer;
        ClearWearer(ent);
        if (body != null)
            LockOut(ent, body.Value);
    }

    /// <summary>
    /// A field that broke keeps every other emitter on the body from forming until its break cooldown is over, so a
    /// spare can't start charging while the broken one still can't.
    /// </summary>
    private void LockOut(Entity<WGEnergyShieldComponent> ent, EntityUid body)
    {
        if (!TryComp<PersonalShieldComponent>(ent, out var personal) ||
            (personal.Runtime.Shatter <= 0f && personal.Runtime.Offline <= 0f))
            return;

        var until = _timing.CurTime + TimeSpan.FromSeconds(_shield.GetStats((ent, personal)).BreakCooldown);
        var lockout = EnsureComp<WGEnergyShieldLockoutComponent>(body);
        if (until <= lockout.Until && lockout.Source != ent.Owner)
            return;

        lockout.Source = ent.Owner;
        lockout.Until = until;
        Dirty(body, lockout);
    }

    private void OnShutdown(Entity<WGEnergyShieldComponent> ent, ref ComponentShutdown args)
    {
        ClearWearer(ent, false);
    }

    private void ClearWearer(Entity<WGEnergyShieldComponent> ent, bool dirty = true)
    {
        if (ent.Comp.Wearer is not { } wearer)
            return;

        ent.Comp.Wearer = null;
        if (dirty)
            Dirty(ent);

        if (!TryComp<WGEnergyShieldWearerComponent>(wearer, out var marker) || marker.Shield != ent.Owner)
            return;

        // Deferred: this often runs inside the marker's own damage handler, when a hit collapses the field.
        marker.Shield = EntityUid.Invalid;
        RemCompDeferred(wearer, marker);
        _movementSpeed.RefreshMovementSpeedModifiers(wearer);
    }

    private void OnGetStats(Entity<WGEnergyShieldComponent> ent, ref GetPersonalShieldStatsEvent args)
    {
        // Every field spins up empty and fills from its regen, so a fresh or swapped emitter is no quicker than waiting.
        args.SpinupChargeCap = 0f;
        if (_timing.CurTime < ent.Comp.RechargeAt)
            args.RegenRate = 0f;
    }

    /// <summary>Names an outer suit's armour class in its armour examine, so a wearer knows which emitters form over it.</summary>
    private void OnArmorExamine(Entity<ArmorComponent> ent, ref ArmorExamineEvent args)
    {
        if (!TryComp<ClothingComponent>(ent, out var clothing) || (clothing.Slots & SlotFlags.OUTERCLOTHING) == 0)
            return;

        args.Msg.PushNewline();
        args.Msg.AddMarkupOrThrow(Loc.GetString("wg-energy-shield-armor-class",
            ("class", ArmorClassName(GetArmorClass(ent)))));
    }

    /// <summary>A gun fired from inside the field puts off its recharge, so a gunner can't shoot and refill at once.</summary>
    private void OnWearerShoot(Entity<WGEnergyShieldComponent> ent, ref InventoryRelayedEvent<SelfBeforeGunShotEvent> args)
    {
        if (_net.IsClient || args.Args.Cancelled || ent.Comp.Wearer != args.Args.Shooter)
            return;

        ent.Comp.RechargeAt = _timing.CurTime + ent.Comp.RechargeDelay;
        Dirty(ent);
    }

    private void OnEmp(Entity<WGEnergyShieldComponent> ent, ref EmpPulseEvent args)
    {
        if (!TryComp<PersonalShieldComponent>(ent, out var shield) || shield.Runtime.Charge <= 0f)
            return;

        args.Affected = true;
        shield.Runtime.Charge *= Math.Clamp(ent.Comp.EmpRetention, 0f, 1f);
        ent.Comp.RechargeAt = _timing.CurTime + ent.Comp.RechargeDelay;
        Dirty(ent);

        if (shield.Runtime.Charge <= 0f || !shield.IsUp)
            Collapse(ent, shield);
        else
            Dirty(ent, shield);
    }

    private void OnExamined(Entity<WGEnergyShieldComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        using (args.PushGroup(nameof(WGEnergyShieldComponent)))
        {
            if (ent.Comp.BlocksRanged)
                args.PushMarkup(Loc.GetString("wg-energy-shield-examine-ranged"));
            if (ent.Comp.BlocksStamina)
                args.PushMarkup(Loc.GetString("wg-energy-shield-examine-stamina"));
            args.PushMarkup(Loc.GetString("wg-energy-shield-examine-melee"));
            if (TryComp<PersonalShieldComponent>(ent, out var personal))
            {
                var field = personal.Shield;
                var fill = field.SpinupTime + field.MaxCharge / MathF.Max(field.RegenRate, 0.01f);
                args.PushMarkup(Loc.GetString("wg-energy-shield-examine-charge", ("seconds", (int) MathF.Ceiling(fill))));
            }
            args.PushMarkup(Loc.GetString("wg-energy-shield-examine-armor",
                ("class", ArmorClassName(ent.Comp.MaxArmorClass))));
            args.PushMarkup(ent.Comp.EmpRetention > 0f
                ? Loc.GetString("wg-energy-shield-examine-emp-hardened",
                    ("percent", (int) MathF.Round(ent.Comp.EmpRetention * 100f)))
                : Loc.GetString("wg-energy-shield-examine-emp"));
            if (ent.Comp.SpeedModifier < 1f)
                args.PushMarkup(Loc.GetString("wg-energy-shield-examine-slow",
                    ("percent", (int) MathF.Round((1f - ent.Comp.SpeedModifier) * 100f))));
        }
    }

    private void OnBeforeDamage(Entity<WGEnergyShieldWearerComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (_net.IsClient || args.Cancelled || !args.Damage.AnyPositive())
            return;

        // The routed pass of a hit already charged re-raises with the same tool in the same tick.
        if (args.Tool is { } routed && routed == ent.Comp.LastTool && _timing.CurTick == ent.Comp.LastTick)
            return;

        if (!TryGetRunningShield(ent, out var shield, out var personal))
            return;

        // A plate slotted in since the last armour check: the field fails before this hit, not after.
        if (GetWornArmorClass(ent) > shield.Comp.MaxArmorClass)
        {
            Disrupt(ent, shield);
            return;
        }

        if (args.Tool is { } breaker && HasComp<PersonalShieldBreakerComponent>(breaker))
        {
            Collapse(shield, personal);
            return;
        }

        var kind = Classify(args.Tool);
        var attempt = new WGEnergyShieldBlockAttemptEvent(ent, args.Origin, args.Tool, kind, false,
            shield.Comp.BlocksRanged && kind != WGShieldHitKind.Other);
        RaiseLocalEvent(shield, ref attempt);
        if (!attempt.Blocked)
        {
            if (kind == WGShieldHitKind.Other && args.Tool is { } blade && HasComp<MeleeWeaponComponent>(blade) &&
                args.Origin != ent.Owner)
            {
                Ripple(ent, args.TargetPart, args.Origin, true);
                PassThrough(ent, shield, blade);
            }
            return;
        }

        var cost = GetCost(args.Damage, personal.Shield.BlockDamageModifier) * attempt.CostMultiplier;
        if (cost <= 0f)
            return;

        ent.Comp.LastTool = args.Tool;
        ent.Comp.LastTick = _timing.CurTick;
        args.Cancelled = true;
        Ripple(ent, args.TargetPart, args.Origin, false);

        if (cost <= personal.Runtime.Charge)
        {
            Spend(shield, personal, cost);
            return;
        }

        // Not enough charge for the whole hit: the field takes what it can and the rest lands.
        var through = 1f - personal.Runtime.Charge / cost;
        Spend(shield, personal, personal.Runtime.Charge);

        var rest = new DamageSpecifier();
        foreach (var (type, amount) in args.Damage.DamageDict)
            rest.DamageDict[type] = amount > FixedPoint2.Zero ? amount * through : amount;

        args.Applied = _damageable.TryChangeDamage(ent.Owner, rest, args.IgnoreResistances, args.InterruptsDoAfters,
            origin: args.Origin, armorPenetration: args.ArmorPenetration, partMultiplier: args.PartMultiplier,
            targetPart: args.TargetPart, tool: args.Tool, originFlag: args.OriginFlag);
    }

    private void OnBeforeStamina(Entity<WGEnergyShieldWearerComponent> ent, ref BeforeStaminaDamageEvent args)
    {
        if (_net.IsClient || args.Cancelled || args.Value <= 0f || args.Source is not { } source || source == ent.Owner)
            return;

        if (!TryGetRunningShield(ent, out var shield, out var personal))
            return;

        // Only shots, beams and thrown things are stopped: blades, batons, fists and shoves pass. A bolt or a thrown baton
        // tires through its own collision, so with no tool named the source is what hit.
        var blow = args.With is { } with && HasComp<MeleeWeaponComponent>(with) && !HasComp<ProjectileComponent>(with) &&
            !HasComp<ThrownItemComponent>(with);
        var kind = blow ? WGShieldHitKind.Other : Classify(args.With ?? source);
        var attempt = new WGEnergyShieldBlockAttemptEvent(ent, source, args.With, kind, true,
            shield.Comp.BlocksStamina && kind != WGShieldHitKind.Other);
        RaiseLocalEvent(shield, ref attempt);
        if (!attempt.Blocked)
            return;

        Ripple(ent, null, source, false);
        var cost = args.Value * shield.Comp.StaminaCost * attempt.CostMultiplier;
        if (cost > personal.Runtime.Charge)
        {
            // A partial stop: the field soaks what it can and the rest still tires the wearer.
            args.Value *= 1f - personal.Runtime.Charge / cost;
            Spend(shield, personal, personal.Runtime.Charge);
            return;
        }

        args.Cancelled = true;
        Spend(shield, personal, cost);
    }

    private void OnWearerEquipped(Entity<WGEnergyShieldWearerComponent> ent, ref DidEquipEvent args)
    {
        if (args.Slot != OuterSlot || !TryComp<WGEnergyShieldComponent>(ent.Comp.Shield, out var shield) ||
            GetArmorClass(args.Equipment) <= shield.MaxArmorClass)
            return;

        Disrupt(ent, (ent.Comp.Shield, shield));
    }

    private void OnRefreshSpeed(Entity<WGEnergyShieldWearerComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (TryComp<WGEnergyShieldComponent>(ent.Comp.Shield, out var shield) && shield.SpeedModifier != 1f)
            args.ModifySpeed(shield.SpeedModifier, shield.SpeedModifier);
    }

    /// <summary>How a hit was delivered, read off the tool that dealt it.</summary>
    public WGShieldHitKind Classify(EntityUid? tool)
    {
        if (tool is not { } with)
            return WGShieldHitKind.Other;
        if (HasComp<ProjectileComponent>(with))
            return WGShieldHitKind.Projectile;
        if (HasComp<HitscanBasicDamageComponent>(with) || HasComp<HitscanStaminaDamageComponent>(with))
            return WGShieldHitKind.Hitscan;
        if (HasComp<ThrownItemComponent>(with))
            return WGShieldHitKind.Thrown;
        return WGShieldHitKind.Other;
    }

    /// <summary>
    /// Whether the body's running field meets this shot before it lands, so armour that turns rounds aside lets the
    /// field go first. A field over armour too heavy for it fails before the hit and doesn't count.
    /// </summary>
    public bool MeetsShot(EntityUid body, EntityUid? origin, EntityUid tool)
    {
        if (!TryComp<WGEnergyShieldWearerComponent>(body, out var wearer) ||
            !TryGetRunningShield((body, wearer), out var shield, out _) ||
            GetWornArmorClass(body) > shield.Comp.MaxArmorClass)
            return false;

        if (HasComp<PersonalShieldBreakerComponent>(tool))
            return true;

        var kind = Classify(tool);
        var attempt = new WGEnergyShieldBlockAttemptEvent(body, origin, tool, kind, false,
            shield.Comp.BlocksRanged && kind != WGShieldHitKind.Other);
        RaiseLocalEvent(shield, ref attempt);
        return attempt.Blocked;
    }

    /// <summary>The armour class of whatever the body wears in its outer clothing slot.</summary>
    public WGShieldArmorClass GetWornArmorClass(EntityUid body)
    {
        return _inventory.TryGetSlotEntity(body, OuterSlot, out var suit)
            ? GetArmorClass(suit.Value)
            : WGShieldArmorClass.Light;
    }

    /// <summary>
    /// A suit's armour class: its average reduction across Blunt, Slash, Piercing and Heat, counting what an inserted
    /// plate absorbs.
    /// </summary>
    public WGShieldArmorClass GetArmorClass(EntityUid suit)
    {
        TryComp<ArmorComponent>(suit, out var armor);
        ArmorPlateItemComponent? plate = null;
        if (_plates.TryGetActivePlate(suit, out var active))
            plate = active.Comp;
        if (armor == null && plate == null)
            return WGShieldArmorClass.Light;

        var reduction = 0f;
        foreach (var type in ClassTypes)
        {
            var passed = armor?.Modifiers.Coefficients.GetValueOrDefault(type, 1f) ?? 1f;
            if (plate != null)
                passed *= 1f - Math.Min(plate.AbsorptionRatios.GetValueOrDefault(type, 0f), 1f);
            reduction += 1f - passed;
        }
        reduction /= ClassTypes.Length;

        return reduction <= LightArmorLimit ? WGShieldArmorClass.Light
            : reduction <= MediumArmorLimit ? WGShieldArmorClass.Medium
            : WGShieldArmorClass.Heavy;
    }

    private string ArmorClassName(WGShieldArmorClass armorClass)
    {
        return Loc.GetString(armorClass switch
        {
            WGShieldArmorClass.Light => "wg-energy-shield-class-light",
            WGShieldArmorClass.Medium => "wg-energy-shield-class-medium",
            _ => "wg-energy-shield-class-heavy",
        });
    }

    private static float GetCost(DamageSpecifier damage, DamageModifierSet modifiers)
    {
        var cost = 0f;
        foreach (var (type, amount) in damage.DamageDict)
        {
            if (amount > FixedPoint2.Zero)
                cost += amount.Float() * modifiers.Coefficients.GetValueOrDefault(type, 1f);
        }

        return cost;
    }

    private bool TryGetRunningShield(Entity<WGEnergyShieldWearerComponent> ent,
        out Entity<WGEnergyShieldComponent> shield, out PersonalShieldComponent personal)
    {
        shield = default;
        personal = default!;
        if (!TryComp<WGEnergyShieldComponent>(ent.Comp.Shield, out var comp) ||
            !TryComp(ent.Comp.Shield, out personal!) ||
            !personal.IsUp || personal.Runtime.Charge <= 0f ||
            !_inventory.InSlotWithFlags(ent.Comp.Shield, personal.Shield.RequiredSlot))
            return false;

        shield = (ent.Comp.Shield, comp);
        return true;
    }

    private void Spend(Entity<WGEnergyShieldComponent> shield, PersonalShieldComponent personal, float cost)
    {
        personal.Runtime.Charge = MathF.Max(personal.Runtime.Charge - cost, 0f);
        shield.Comp.RechargeAt = _timing.CurTime + shield.Comp.RechargeDelay;
        Dirty(shield);

        if (personal.Runtime.Charge <= 0f)
        {
            Collapse(shield, personal);
            return;
        }

        if (personal.Visuals.DamageFlareTime > 0f)
            personal.Runtime.DamageFlareUntil = _timing.CurTime + TimeSpan.FromSeconds(personal.Visuals.DamageFlareTime);
        Dirty(shield, personal);

        if (shield.Comp.Wearer is { } wearer)
            _audio.PlayPvs(shield.Comp.BlockSound, wearer);
    }

    /// <summary>
    /// Tells nearby clients which limb a hit met the field on. A hit with no part named lands where its source aims,
    /// else on the torso.
    /// </summary>
    private void Ripple(EntityUid wearer, TargetBodyPart? part, EntityUid? origin, bool through)
    {
        var zone = part ?? (TryComp<TargetingComponent>(origin, out var aim) ? aim.Target : TargetBodyPart.Torso);

        // On a custom body, the limb wound routing would have put the hit on, so the ripple lands on that part.
        var limb = _targets.TryResolveAvailable(wearer, zone, out var hit, _targets.LimbFor(origin, zone)) &&
                   TryComp<WGLimbComponent>(hit, out var placed)
            ? placed.Order
            : -1;

        RaiseNetworkEvent(new WGEnergyShieldHitEvent(GetNetEntity(wearer), zone, limb, through),
            Filter.Pvs(wearer, entityManager: EntityManager));
    }

    /// <summary>
    /// A blow the field let through: it puts off the field's recharge like a hit would and plays a muffled ripple.
    /// </summary>
    private void PassThrough(Entity<WGEnergyShieldWearerComponent> ent, Entity<WGEnergyShieldComponent> shield,
        EntityUid blade)
    {
        // Wolfmed's routed pass of the same blow re-raises it this tick.
        ent.Comp.LastTool = blade;
        ent.Comp.LastTick = _timing.CurTick;

        // A fighter at arm's length keeps a gunner's field from coming back.
        shield.Comp.RechargeAt = _timing.CurTime + shield.Comp.RechargeDelay;
        Dirty(shield);

        _audio.PlayPvs(shield.Comp.PassSound, ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_net.IsClient)
            return;

        _armorCheckAccumulator += frameTime;
        if (_armorCheckAccumulator < ArmorCheckInterval)
            return;
        _armorCheckAccumulator = 0f;

        // A plate slotted into a worn suit changes its class without an equip event, so running fields are checked.
        _overArmored.Clear();
        var wearers = EntityQueryEnumerator<WGEnergyShieldWearerComponent>();
        while (wearers.MoveNext(out var uid, out var wearer))
        {
            if (TryComp<WGEnergyShieldComponent>(wearer.Shield, out var shield) &&
                GetWornArmorClass(uid) > shield.MaxArmorClass)
                _overArmored.Add((uid, wearer.Shield));
        }

        foreach (var (body, shield) in _overArmored)
        {
            if (TryComp<WGEnergyShieldWearerComponent>(body, out var wearer) &&
                TryComp<WGEnergyShieldComponent>(shield, out var comp))
                Disrupt((body, wearer), (shield, comp));
        }
    }

    /// <summary>Armour now too heavy for the running field: it shuts down.</summary>
    private void Disrupt(Entity<WGEnergyShieldWearerComponent> ent, Entity<WGEnergyShieldComponent> shield)
    {
        _toggle.TryDeactivate(shield.Owner, ent.Owner);
        if (_net.IsServer)
            _popup.PopupEntity(Loc.GetString("wg-energy-shield-disrupted"), ent, ent, PopupType.MediumCaution);
    }

    private void Collapse(Entity<WGEnergyShieldComponent> shield, PersonalShieldComponent personal)
    {
        var wearer = shield.Comp.Wearer;
        _shield.Fracture((shield, personal));

        if (wearer is not { } body)
            return;

        _audio.PlayPvs(shield.Comp.CollapseSound, body);
        _popup.PopupEntity(Loc.GetString("wg-energy-shield-collapse-others", ("wearer", body)), body,
            Filter.PvsExcept(body), true, PopupType.MediumCaution);
        _popup.PopupEntity(Loc.GetString("wg-energy-shield-collapse-self"), body, body, PopupType.LargeCaution);
    }
}

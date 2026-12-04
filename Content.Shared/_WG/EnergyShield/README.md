# EnergyShield

Worn personal energy shields with one rule: the field stops what moves fast and lets what moves slow through. Shots,
beams and thrown objects are stopped from the field's charge; blades, batons and fists pass straight through, so
closing to melee beats emptying a magazine into a shielded target. The wearer can fire from inside the field, but each
shot puts off its recharge.

Players wear an emitter in any neck slot (`neck`, `neck2`, `neck3`) and switch it on with alt-use or the action.
A body runs one field at a time, and each emitter refuses to form over outer armour heavier than it allows:

| Emitter | Charge | Armour | EMP kept | Where |
|---|---|---|---|---|
| Civilian (`WGEnergyShieldCivilian`) | 150 | light | none | autolathe, the Wolfgate vendor |
| Tactical (`WGEnergyShieldMilitary`) | 250 | medium | none | faction techfabs |
| Patrol (`WGEnergyShieldPatrol`) | 250 | medium | none | TSFMC and Caelestinus security techfabs; the tactical emitter in TSF navy for TSF and the Judges |
| Bulwark (`WGEnergyShieldBulwark`) | 500 | heavy | a quarter | uplink; slows its wearer by 35% |
| Low-energy deflector (`WGEnergyShieldStamina`) | 200 | heavy | none | uplink; stops stun bolts only |

- A running field slows its wearer by 15%, the bulwark's by 35%; an emitter switched off costs nothing.
- Each blocked point of damage costs a point of charge; Heat and Shock cost 1.75, so lasers strip fields fastest.
  A hit bigger than the charge left is partly stopped, the rest lands and the field collapses.
- The field stops recharging for a few seconds after each hit, so sustained fire wears it down.
- Switching a field off keeps its charge, which regenerates as if it were on; switching it back on doesn't refill it.
  A field that broke comes back full once its break cooldown is over.
- Stamina passes a standard field, so security can still stun a shielded civilian. The deflector stops stamina from
  shots, beams and thrown objects (a thrown baton counts as thrown), but not from blows or shoves, and nothing lethal.
- An EMP collapses a field or drains it to its `empRetention`. Mono's shield-breaker rounds shatter it outright.
- Explosions and other hits without a ranged tool pass through; shrapnel is projectiles and is stopped.
- The field sits outside the armour: a round it would stop meets it before ricochet plating (`ArmorDeflection`), which
  only turns rounds once the field is down (`MeetsShot`).
- Armour class is the outer suit's average reduction across Blunt, Slash, Piercing and Heat: light up to 20%,
  medium up to 40%, heavy above, counting what an inserted armour plate absorbs. Running fields are checked every
  half second, so a plate slotted into a worn suit shuts the field down at once. An outer suit's armour examine names
  its class, and an emitter that won't form names what you wear and what it allows.
- A blow the field lets through puts off its recharge as a hit would, plays a muffled ripple, and flashes the field red
  where it parted open.

- The field is drawn as a hex lattice pulled tight over the wearer's sprite, limbs, clothes and held items alike. It
  wraps up from the feet while it spins up, flakes away upward when switched off, bursts outward when knocked out,
  and ripples on the limb a hit lands on: brightly for a stopped hit, or flashing red and parting open when a melee blow
  slips through. A full field
  left alone drops its interior hexes five seconds after its last spin-up, hit or charge loss into a subtle shimmering
  rim so active shields stay readable before the first shot, and flares back for a hit or while it recharges; switching
  off and bursting always show. The server
  sends the limb in `WGEnergyShieldHitEvent`; `WGEnergyShieldSkinSystem` (client) runs the `WGEnergyShieldSkin`
  shader as a post-shader pass on the wearer's sprite, for every personal shield. Mono's bubble overlay is off.
- On a custom body (`BodyRig`) a ripple lands on the part the hit would have struck, picked as wound routing picks
  it, and spreads by that part's size: the server sends the limb's part number and the client finds where that part
  shows in the facing and frame drawn (`BodyRigSystem.TryGetPartPlace`). Any other body ripples where a human has the
  limb.

Entry points: `WGEnergyShieldComponent` sits next to Mono's `PersonalShieldComponent`, which keeps the charge,
spin-up, regen and fracture. `WGEnergyShieldSystem` decides what the field stops, on the
`WGEnergyShieldWearerComponent` marker it puts on the body, ahead of Wolfmed's damage routing; a partly stopped hit
is cancelled and re-applied at its reduced size. Other systems can change what a field stops, or what it costs,
through `WGEnergyShieldBlockAttemptEvent`. A marked line in `SharedPersonalShieldSystem` keeps Mono's block-everything
handler off these emitters. ASF's Aegis builtin shield and the TSFMC M92-X tacsuit's follow the same rules (300 charge,
12 regen, heavy armour, a quarter kept through an EMP). `WGEnergyShieldTest` covers it.

Other suit shields are retired: the CV-53, ENFORCER MKII and MEDUSA lost theirs for armour specializations, and
the modsuit energy shield module is gone (`ModsuitModuleEnergyShield` migrates to nothing).

## Credits

The design takes its cues from Meridian Rift's energy shield accessories, written fresh here; no code was ported.
The emitter icons (`icon`, `icon-tsf` and their `-colors` overlays, which take the field's colour) are drawn for
Wolfgate. The worn states in `emitter.rsi` are from Meridian Rift
(https://github.com/Aphelion-Moon/Meridian-Rift, `modular_nova/modules/energy_shield/icons`), carrying the art of
NovaSector, Skyrat-tg and tgstation, under CC-BY-SA-3.0, tinted per emitter.

<!-- WOLFGATE-GENERATED START -->
<!-- Generated by python Tools/_WG/Ci/modules.py --write. Don't edit by hand. -->

## Files

### Shared

- [`Content.Shared/_WG/EnergyShield/WGEnergyShieldComponent.cs`](WGEnergyShieldComponent.cs)
- [`Content.Shared/_WG/EnergyShield/WGEnergyShieldEvents.cs`](WGEnergyShieldEvents.cs)
- [`Content.Shared/_WG/EnergyShield/WGEnergyShieldSystem.cs`](WGEnergyShieldSystem.cs)
- [`Content.Shared/_WG/EnergyShield/WGEnergyShieldWearerComponent.cs`](WGEnergyShieldWearerComponent.cs)

### Client

- [`Content.Client/_WG/EnergyShield/WGEnergyShieldSkinComponent.cs`](../../../Content.Client/_WG/EnergyShield/WGEnergyShieldSkinComponent.cs)
- [`Content.Client/_WG/EnergyShield/WGEnergyShieldSkinSystem.cs`](../../../Content.Client/_WG/EnergyShield/WGEnergyShieldSkinSystem.cs)

### Integration tests

- [`Content.IntegrationTests/Tests/_WG/EnergyShield/WGEnergyShieldCustomBodyTest.cs`](../../../Content.IntegrationTests/Tests/_WG/EnergyShield/WGEnergyShieldCustomBodyTest.cs)
- [`Content.IntegrationTests/Tests/_WG/EnergyShield/WGEnergyShieldTest.cs`](../../../Content.IntegrationTests/Tests/_WG/EnergyShield/WGEnergyShieldTest.cs)

### Prototypes

- [`Resources/Prototypes/_WG/EnergyShield/emitters.yml`](../../../Resources/Prototypes/_WG/EnergyShield/emitters.yml)
- [`Resources/Prototypes/_WG/EnergyShield/lathe.yml`](../../../Resources/Prototypes/_WG/EnergyShield/lathe.yml)
- [`Resources/Prototypes/_WG/EnergyShield/shaders.yml`](../../../Resources/Prototypes/_WG/EnergyShield/shaders.yml)
- [`Resources/Prototypes/_WG/EnergyShield/uplink.yml`](../../../Resources/Prototypes/_WG/EnergyShield/uplink.yml)

### Localization

- [`Resources/Locale/en-US/_WG/EnergyShield/energy-shield.ftl`](../../../Resources/Locale/en-US/_WG/EnergyShield/energy-shield.ftl)

### Textures

- [`Resources/Textures/_WG/EnergyShield/emitter.rsi/`](../../../Resources/Textures/_WG/EnergyShield/emitter.rsi/)
- [`Resources/Textures/_WG/EnergyShield/Shaders/field_skin.swsl`](../../../Resources/Textures/_WG/EnergyShield/Shaders/field_skin.swsl)

## Non-modular edits

- [`Content.Client/_Mono/PersonalShield/PersonalShieldSystem.cs`](../../../Content.Client/_Mono/PersonalShield/PersonalShieldSystem.cs): the hex skin on the wearer's sprite replaces the bubble overlay
- [`Content.Shared/_Mono/PersonalShield/PersonalShieldEvents.cs`](../../_Mono/PersonalShield/PersonalShieldEvents.cs)
  - most charge a field spinning up may hold
  - no cap unless a system sets one
- [`Content.Shared/_Mono/PersonalShield/SharedPersonalShieldSystem.cs`](../../_Mono/PersonalShield/SharedPersonalShieldSystem.cs)
  - WGEnergyShieldSystem decides what a Wolfgate energy shield stops.
  - a field switched off and on again resumes its own charge, not a full one
- [`Content.Shared/Weapons/Hitscan/Systems/HitscanStunSystem.cs`](../../Weapons/Hitscan/Systems/HitscanStunSystem.cs): name the beam, so a deflector can tell it from a shove
- [`Resources/Locale/en-US/_Mono/store/uplink-catalog.ftl`](../../../Resources/Locale/en-US/_Mono/store/uplink-catalog.ftl): suit shields are retired; it carries trauma gel instead.
- [`Resources/migration.yml`](../../../Resources/migration.yml): suit-integrated shields gave way to worn energy shield emitters
- [`Resources/Prototypes/_Mono/Entities/Clothing/OuterClothing/Hardsuits/phaethon_dynasty.yml`](../../../Resources/Prototypes/_Mono/Entities/Clothing/OuterClothing/Hardsuits/phaethon_dynasty.yml)
  - suit shields are retired; worn energy shield emitters replace them.
  - the blast liner replaces its retired shield.
  - blast liner and auto-tourniquet, in place of the retired shield.
  - the shield these lines described is retired.
- [`Resources/Prototypes/_Mono/Entities/Clothing/OuterClothing/Hardsuits/tsfmc.yml`](../../../Resources/Prototypes/_Mono/Entities/Clothing/OuterClothing/Hardsuits/tsfmc.yml)
  - its built-in shield stops shots, not blades.
  - the built-in shield, at Aegis grade on the energy shield rules
  - the shield these lines described is retired.
- [`Resources/Prototypes/_Mono/Entities/Clothing/OuterClothing/Hardsuits/ui.yml`](../../../Resources/Prototypes/_Mono/Entities/Clothing/OuterClothing/Hardsuits/ui.yml)
  - suit shields are retired; worn energy shield emitters replace them.
  - trauma gel, in place of the retired shield's bleed stop.
  - the shield these lines described is retired.
- [`Resources/Prototypes/_Mono/Entities/Clothing/OuterClothing/Hardsuits/viper_group.yml`](../../../Resources/Prototypes/_Mono/Entities/Clothing/OuterClothing/Hardsuits/viper_group.yml)
  - suit shields are retired; worn energy shield emitters replace them.
  - the ablative coat replaces its retired shield.
  - a brute ablative coat, in place of the retired shield.
  - the shield these lines described is retired.
- [`Resources/Prototypes/_Mono/Entities/Structures/Machines/lathe.yml`](../../../Resources/Prototypes/_Mono/Entities/Structures/Machines/lathe.yml)
  - civilian and tactical energy shield emitters
  - civilian and patrol energy shield emitters
- [`Resources/Prototypes/_NF/Entities/Structures/Machines/lathe.yml`](../../../Resources/Prototypes/_NF/Entities/Structures/Machines/lathe.yml): civilian and patrol energy shield emitters
- [`Resources/Prototypes/Entities/Structures/Machines/lathe.yml`](../../../Resources/Prototypes/Entities/Structures/Machines/lathe.yml): the civilian energy shield emitter

<!-- WOLFGATE-GENERATED END -->

# MeleeCombat

Stamina-driven melee for every species, with no dice. Every option costs stamina, and running out leaves a fighter
unable to guard, swing or dodge. Nothing is rolled: the same inputs at the same moment always end the same way, and
the attacker's client predicts the result.

Keys are in the human context (options, "Melee combat"), in combat mode only:

| Key | Default | What it does |
|---|---|---|
| Guard | Space (hold) | A frontal cone (120°) turns blows into stamina loss and slows you. Holding it drains stamina. If the stamina runs out, the guard breaks and you're exposed. |
| (tap Guard) | | Raising guard opens a quarter-second parry window, once a second. A parried light blow leaves the attacker exposed, locked out of attacking, slowed and winded, and your next blow is a riposte. |
| Heavy | right click | Winds up a telegraphed heavy blow (red wedge) that lands on its own when the windup ends, for 1.5× damage. The stamina is paid up front. A blow that lands in the first half of the windup breaks it; past that the heavy is committed and only hurts. |
| (Guard during a windup) | | Feint: breaks off the windup. Anyone who raised guard against it loses their parry and is vulnerable (no parry, double guard cost). |
| Dodge | Alt while moving | Dashes the way you move. Blows miss you for a moment. Each dodge in a chain costs more. |
| Bait | N | Offer an opening at your targeted part. If the nearest fighter in front aims at the same part, they're exposed, can't attack and lose stamina, and a second bait within 30 s knocks them down. If nobody bites, it costs you. The torso, which everyone aims at by default, can't be baited. |
| Attack mode | U | Cycles the held weapon's mode: Slash, Stab, Strike or Sunder, depending on its damage. A panel beside the targeting doll shows it in combat mode (click to cycle), and examining a weapon names it. |

- **Riposte ready** (gold ring) and **vulnerable** (purple ring) show too.
- **Exposed** (orange ring): you take 25% more melee damage, can't guard, and move slower.
- **Bind**: if a guard raised within `BindWindow` stops a blow aimed at the same body region you're targeting (head,
  arms or legs; not the torso), the weapons lock. A guard held longer only blocks. The attacker can't attack for a moment, and you recover stamina and get a wider next
  parry. A bind has a cooldown.
- **Clash**: a heavy blow into a fresh guard, or into a heavy windup at least 70% done, clashes. Clash power is
  heavy damage × mode × wielding × remaining stamina, with both sides counted as heavy blows. If one side is 25% stronger, the weaker weapon is knocked from its
  hand. Otherwise both sides reel.
- **Modes** convert damage (Stab turns most Slash to Piercing) and change armour penetration, windup, stamina, guard
  drain and clash power. They also lower Wolfmed's thresholds for their wounds: Slash for arteries and tendons, Stab
  for deep bleeds, Strike for concussions and dislocations. Sunder is weak against flesh but strong against armour
  and guards.
- Light swings cost a little stamina each. Unarmed bodies guard at double cost.
- NPC humanoids read telegraphs: one with the windup in its front half turns and guards a quarter second in, until
  it has passed. NPCs never parry.

Entry points:

- `WGMeleeCombatSystem` (shared): its partials cover guard and defense, and windups, feints, dodges, baits and modes.
  It's called from marked hooks in `SharedMeleeWeaponSystem`: `CanSwing` before a swing spends its cooldown, `OnSwing`
  after it, and `TryDefend` for each body a blow is about to hit. Only a heavy blow from a player's key needs the windup;
  heavy blows made by code (multihit follow-ups, scripts) swing at once.
- `WGMeleeModeHudSystem` (client): the attack mode panel, placed left of the targeting doll in the popup layer. A
  click sends `WGCycleMeleeModeEvent`, predicted like the key.
- `WGMeleeWindupInputSystem` (client): sends the windup instead of an instant heavy blow, swings at the cursor when the
  windup ends, and owns `WGMeleeOverlay`.
- `WGMeleeNpcGuardSystem` (server): the NPC reaction.

Every number is a `WGMeleeStat` in the `wgMeleeTuning` prototype `WGMeleeDefault`. Each one is read through
`WGMeleeStatEvent`, which is raised on the weapon and then the body. A trait, augment, skill or piece of gear changes
a number by subscribing to that event; nothing reads a tuning value directly. Per-item numbers need no code:
`WGMeleeStatModifiers` multiplies and adds to stats when its item is the weapon (a greatsword's longer windup), or,
with `offhand: true`, whenever it's held (a buckler's wider guard). A weapon can pin its own modes with
`WGMeleeModes`. Otherwise it gets the tuning's `autoModes` for its main damage type.

Shields: holding guard while a shield's block is raised (the upstream block action, which roots you in place)
widens the guard cone by `ShieldGuardArc` and multiplies its cost by `ShieldGuardCost`. Both are read with the shield
as the weapon, so one shield can be better at it than another. A blow that breaks through still meets the shield's
own damage reduction.

Upstream's goob heavy-attack stamina line is commented out, since the windup pays for the blow. That line also gave
back stamina on a heavy blow that hit nothing.

`WGMeleeCombatTest` covers per-item modifiers, parry window edges, guard break, the exposed bonus, interrupted windups, mode conversion,
wound bias, feints, baits, binds and clashes.

## Credits

The design takes its cues from Azure Peak's combat (guard, parry, feint, bait, dodge and intents), rewritten from
scratch for SS14. No code was ported.

<!-- WOLFGATE-GENERATED START -->
<!-- Generated by python Tools/_WG/Ci/modules.py --write. Don't edit by hand. -->

## Files

### Server

- [`Content.Server/_WG/MeleeCombat/WGMeleeNpcGuardSystem.cs`](WGMeleeNpcGuardSystem.cs)

### Shared

- [`Content.Shared/_WG/MeleeCombat/WGMeleeCombatantComponent.cs`](../../../Content.Shared/_WG/MeleeCombat/WGMeleeCombatantComponent.cs)
- [`Content.Shared/_WG/MeleeCombat/WGMeleeCombatSystem.cs`](../../../Content.Shared/_WG/MeleeCombat/WGMeleeCombatSystem.cs)
- [`Content.Shared/_WG/MeleeCombat/WGMeleeCombatSystem.Defense.cs`](../../../Content.Shared/_WG/MeleeCombat/WGMeleeCombatSystem.Defense.cs)
- [`Content.Shared/_WG/MeleeCombat/WGMeleeCombatSystem.Moves.cs`](../../../Content.Shared/_WG/MeleeCombat/WGMeleeCombatSystem.Moves.cs)
- [`Content.Shared/_WG/MeleeCombat/WGMeleeEvents.cs`](../../../Content.Shared/_WG/MeleeCombat/WGMeleeEvents.cs)
- [`Content.Shared/_WG/MeleeCombat/WGMeleePrototypes.cs`](../../../Content.Shared/_WG/MeleeCombat/WGMeleePrototypes.cs)
- [`Content.Shared/_WG/MeleeCombat/WGMeleeStatModifiersComponent.cs`](../../../Content.Shared/_WG/MeleeCombat/WGMeleeStatModifiersComponent.cs)

### Client

- [`Content.Client/_WG/MeleeCombat/WGMeleeModeHud.cs`](../../../Content.Client/_WG/MeleeCombat/WGMeleeModeHud.cs)
- [`Content.Client/_WG/MeleeCombat/WGMeleeModeHudSystem.cs`](../../../Content.Client/_WG/MeleeCombat/WGMeleeModeHudSystem.cs)
- [`Content.Client/_WG/MeleeCombat/WGMeleeOverlay.cs`](../../../Content.Client/_WG/MeleeCombat/WGMeleeOverlay.cs)
- [`Content.Client/_WG/MeleeCombat/WGMeleeWindupInputSystem.cs`](../../../Content.Client/_WG/MeleeCombat/WGMeleeWindupInputSystem.cs)

### Integration tests

- [`Content.IntegrationTests/Tests/_WG/MeleeCombat/WGMeleeCombatTest.cs`](../../../Content.IntegrationTests/Tests/_WG/MeleeCombat/WGMeleeCombatTest.cs)
- [`Content.IntegrationTests/Tests/_WG/MeleeCombat/WGMeleeModeHudTest.cs`](../../../Content.IntegrationTests/Tests/_WG/MeleeCombat/WGMeleeModeHudTest.cs)

### Prototypes

- [`Resources/Prototypes/_WG/MeleeCombat/guidebook.yml`](../../../Resources/Prototypes/_WG/MeleeCombat/guidebook.yml)
- [`Resources/Prototypes/_WG/MeleeCombat/modes.yml`](../../../Resources/Prototypes/_WG/MeleeCombat/modes.yml)
- [`Resources/Prototypes/_WG/MeleeCombat/tuning.yml`](../../../Resources/Prototypes/_WG/MeleeCombat/tuning.yml)

### Localization

- [`Resources/Locale/en-US/_WG/MeleeCombat/melee-combat.ftl`](../../../Resources/Locale/en-US/_WG/MeleeCombat/melee-combat.ftl)

### Guidebook

- [`Resources/ServerInfo/_WG/MeleeCombat/Guidebook/MeleeCombat.xml`](../../../Resources/ServerInfo/_WG/MeleeCombat/Guidebook/MeleeCombat.xml)

## Non-modular edits

- [`Content.Client/Input/ContentContexts.cs`](../../../Content.Client/Input/ContentContexts.cs): guard, dodge, bait and attack mode keys
- [`Content.Client/Options/UI/Tabs/KeyRebindTab.xaml.cs`](../../../Content.Client/Options/UI/Tabs/KeyRebindTab.xaml.cs): guard, dodge, bait and attack mode keys
- [`Content.Client/Weapons/Melee/MeleeWeaponSystem.cs`](../../../Content.Client/Weapons/Melee/MeleeWeaponSystem.cs)
  - a fighter's heavy blow winds up first
  - a fighter winds a heavy blow up first; it lands when the windup ends
- [`Content.Shared/Weapons/Melee/SharedMeleeWeaponSystem.cs`](../../../Content.Shared/Weapons/Melee/SharedMeleeWeaponSystem.cs)
  - guard, parry and windups decide each swing
  - a player's heavy blow needs a finished windup and a light one the stamina to swing
  - a swing costs stamina and drops the guard
  - an evasion, guard, parry or bind stops the blow before it hits
  - an evasion, guard, parry or clash stops the blow on that body before it hits
  - a heavy blow's stamina is paid on its windup; this also refunded it on a whiff
- [`Resources/keybinds.yml`](../../../Resources/keybinds.yml): guard, dodge, bait and attack mode keys, on keys free in the human context
- [`Resources/Prototypes/_NF/Guidebook/nf14.yml`](../../../Resources/Prototypes/_NF/Guidebook/nf14.yml): melee combat guide
- [`Resources/Prototypes/Entities/Mobs/Species/base.yml`](../../../Resources/Prototypes/Entities/Mobs/Species/base.yml): species fight with guard, parry, dodge and windups

<!-- WOLFGATE-GENERATED END -->

# Numob

Numob replaces simple mob behaviour with a modular system. A mob's family decides how it behaves: Soldiers use cover
and shoot, a pack of animals surrounds its prey, zombies stand still until they see someone. In its current state,
it is intended as a developer's resource and is not used by anything in-game.

Simple mobs are only converted while `wg.npc.numob_convert` is on. The arena map holds a room for each family.

## Glossary

- **Numob** - this system. Its main system, component, cvars, commands and files are named `Numob` or `numob`.
  The other parts keep the shorter `Mob` prefix (`MobSenses`, `mobFamily`, `mob_traits.yml`).
- **Simple mob** - a mob whose original root task is in a `mobConvertRoots` list, such as `SimpleHostileCompound`.
- **Root task** - the HTN task a mob runs (`rootTask` on its `HTN` component). Numob's root task is `WGNumobCompound`.
- **Original root task** - the root task on the mob's prototype. A mob goes back to it when numob is switched off.
- **Branch** - one entry of a root task: preconditions, then the tasks to run when they all pass.
- **Family** - a `mobFamily` prototype. It says which mobs it matches and which traits they get.
- **Trait** - a `mobTrait` prototype: a list of components with values.
- **Layer** - the slot a trait fills: Body, Doctrine, Ability or Tuning.
- **Convert** - numob swaps a simple mob's root task to `WGNumobCompound` as the mob spawns.
- **Hostile** - an entity the mob knows about and its faction is hostile to.
- **Target** - the one hostile the mob has picked to fight.
- **Threat** - whoever last hurt the mob. For a mob with `MobWary`, what it is watching or running from.
- **Ally** - a living mob of the same or a friendly faction.
- **Squad** - the mobs of one faction that share a home grid and stand within `squadRange` of its first member. Each
  member has a role in a fight: Line, Flank, Suppress, Rest, or in a retreat FallBack and Cover.
- **Squad confidence** - one value from 0 to 1 per squad: members alive, their health, guns against the hostiles'
  guns, a leader alive and members fleeing.
- **Awareness** - how far a mob is from noticing a hostile it can see or hear, from 0 to 1. At 1 the hostile is known.
- **Difficulty** - four multipliers (aim, awareness, tactics, toughness) from `MobDifficulty` or a cvar. 1 is normal,
  higher is harder.
- **Alert** - a position the mob has not seen a hostile at itself. Contact: an ally sees a hostile there. Loud: a
  gunshot or a hit came from there. Quiet: the target was lost there.
- **Asleep** - paused because no player is in range (`npc.pause_when_no_players_in_range`). Every mob does this.
  A numob that is fighting, fleeing, away from its home or gathering items stays awake for `awakeLinger`
  (`MobSenses`, 30 seconds) after the last player left its range.
- **Dormant** - standing still until it sees a hostile, is hurt or hears a loud sound, because the mob has
  `MobDormant`.
- **Idle spot** - an object on the grid a calm mob spends time at: a fire to stand by, a seat to sit on or a bed to
  rest in.
- **Resting** - lying in a bed. A resting mob sees nothing and gets up when hurt, alerted by an ally or woken by a
  loud sound.
- **Routine** - the cycle of activities a calm mob repeats, from `MobRoutine`.
- **Home** - the spot where the mob stood when numob started on it.
- **Home area** - a box on a grid that a group of mobs belongs to. It is the leash of a mob with `area: true` on its
  `MobLeash`.
- **Built-in gun** - the gun component on the mob's own body.
- **Kit** - a `mobWeaponKit` prototype: the weapon, ammunition, off-hand item and sidearm that replace the built-in gun.
- **Marker item** - the worn item that names a mob's kit.
- **Decision** - one entry in a mob's log of what it chose to do.
- **Bark** - a short spoken line.

## Where everything is

- `Resources/Prototypes/_WG/Numob/mob_families.yml` - the families. Start here.
- `Resources/Prototypes/_WG/Numob/mob_traits.yml` - the traits a family lists.
- `Resources/Prototypes/_WG/Numob/numob.yml` - the root task `WGNumobCompound`. Content developers do not edit it.
- `Resources/Prototypes/_WG/Numob/mob_kits.yml` - the kits.
- `Resources/Prototypes/_WG/Numob/mob_hazards.yml` - the hazard sets: which entities and tile effects count as hazards.
- `Resources/Prototypes/_WG/Numob/mob_difficulty.yml` - the difficulty tiers.
- `Resources/Prototypes/_WG/Numob/morale_signals.yml` - the icons for a fleeing and a surrendered mob.
- `Resources/Locale/en-US/_WG/Numob/barks/` - the bark sets, one `.ftl` per set.
- `Resources/Prototypes/_WG/Numob/mob_spawners.yml` - one spawner marker per mob, used by the arena.
- `Resources/Prototypes/_WG/Numob/mob_areas.yml` - the home area marker `WGNumobAreaMarker`.
- `Resources/Maps/_WG/Numob/numob_arena.yml` - the arena map.
- `Content.Server/_WG/Numob/` - the components, the systems, and under `HTN/` the preconditions and operators the
  root task uses.
- `Content.IntegrationTests/Tests/_WG/Numob/` - the tests.

## How a mob gets its behaviour

1. The mob has a `Numob` component. A prototype can carry it, or numob adds it when it converts the mob.
2. `MobFamilySystem` finds the mob's family. A family matches by faction, by a parent prototype, or by a whitelist.
   The matching family with the highest `priority` wins.
3. The family lists traits. Each trait has a layer, and layers are applied in this order whatever order they are
   written in:
   - **Body** - what the mob is: Senses and leash, and for a humanoid doors, aim, items and barks. One per mob.
   - **Doctrine** - how it fights and groups. One per mob. `Suicidal` is the doctrine that adds nothing.
   - **Ability** - an extra, such as leading or carrying a kit. Any number.
   - **Tuning** - changes values only. Any number.
4. Values are merged one by one. A trait only lists what it changes. A value written on the mob's own prototype wins
   over every trait.
5. The mob's root task is swapped to `WGNumobCompound`. Each branch in it needs a component, so a mob only does what its
   traits gave it.

Code never checks which family a mob is in. If two families must differ, they differ in a value.

Run `numob <uid>` in the console to see what a live mob got: Family, traits, root task, whether it is asleep, and a
count of its recent decisions.

## Families that exist

Each family in `mob_families.yml` has a short `desc`.

| Family | Body | Doctrine | Kit | Converted |
|---|---|---|---|---|
| Mercenaries | Humanoid | Soldier | yes | yes |
| Explorers | Humanoid | Soldier | yes | yes |
| Syndicate | Humanoid | Soldier | yes | yes |
| Pirates | Humanoid | Soldier | yes | yes |
| Marines | Humanoid | Soldier | yes | yes |
| Wizards | Humanoid | Soldier | no | yes |
| Punks | Humanoid | Raider | yes | yes |
| Squatters | Humanoid | Raider | no | yes |
| Outlaws | Humanoid | Raider | no | yes |
| Cultists | Humanoid | Fanatic | yes | yes |
| VoidShades | Humanoid | Fanatic | no | yes |
| Monolithic | Animal | Fanatic | no | yes |
| Zombies | Undead | Suicidal | no | yes |
| Risen | Undead | Suicidal | no | yes |
| Silicons | Construct | Suicidal | no | yes |
| Constructs | Construct | Suicidal | no | yes |
| Xenos | Animal | Hive | no | yes |
| Argocytes | Animal | Pack | no | yes |
| Dinosaurs | Animal | Pack | no | yes |
| DinosaurBosses | Animal | Suicidal | no | yes |
| FaunaPacks | Animal | Pack | no | yes |
| Wildlife | Animal | Pack | no | yes |
| CavernHorrors | Animal | Predator | no | yes |
| Flesh | Animal | Predator | no | yes |
| FaunaPredators | Animal | Predator | no | yes |
| Cats | Animal | Predator | no | yes |
| Stalkers | Animal | Predator | no | yes |
| FaunaTerritorial | Animal | Territorial | no | yes |
| Livestock | Animal | Herd | no | yes |
| Vermin | Animal | Prey | no | yes |
| Bosses | Animal | Suicidal | no | no |
| Companions | Animal | Suicidal | no | no |
| Neutrals | Animal | Suicidal | no | no |
| AnyUndead | Undead | Suicidal | no | no |
| AnyConstruct | Construct | Suicidal | no | no |
| AnyHumanoid | Humanoid | Soldier | no | no |
| AnyAnimal | Animal | Predator | no | no |

What each doctrine does:

- **Soldier** - holds cover, shoots in turns, flanks. Treats downed and dead allies (`MobAid`).
- **Raider** - Soldier with brittle morale. Bold in numbers, runs when allies drop, comes back. Treats allies too.
- **Fanatic** - all come when one sees a hostile. Never takes cover or runs.
- **Hive** - a lone one ambushes. Xenos also have the Hivemind trait (see `MobHive`).
- **Pack** - surrounds the target, then all rush together.
- **Predator** - hunts alone and breaks off when badly hurt.
- **Territorial** - warns a hostile that comes near, then attacks.
- **Herd** - ignores players, runs together from predators and anyone that hurts it.
- **Prey** - freezes, then runs from anyone.
- **Suicidal** - adds nothing. The mob presses in and never retreats.

What each Ability and Tuning trait adds:

- **RealWeapons**, **RealWeaponsSyndicate**, **RealWeaponsPunk**, **RealWeaponsNoBundle**, **RealWeaponsExplorer**,
  **RealWeaponsCult** - `MobInventory`: a kit in place of the built-in gun. They differ in bags, loot slots and
  supplies.
- **Radio**, **HiveCall** - `MobComms`: reports to allies out of earshot, by radio or silently on the grid.
- **Hivemind**, **HiveStrike** - `MobHive`, and `MobPack` with a tell for the bodies it sends.
- **Leader** - `MobLeader`: steadies allies, and its death shakes them.
- **ElectedLeader** - the same for a leader its squad elected, with a shorter range and a third of the shake.
- **Patrol** - `MobPatrol` for a mob that is not a humanoid.
- **KnowsExplosives** - the mob gets out of reach of a primed explosive, as humanoids and constructs do.
- **Looter**, **Scavenger** - `MobLoot`.
- **SoldierBarks**, **PunkBarks** - the bark sets.
- **Warn** - `MobWary` that warns: the mob tells a player to leave before it attacks. Punks and Explorers have it.
- **Medic** - `MobAid` as a medic, and a defibrillator and two brute packs in the bag.
- **Aggressive**, **Cautious** - longer bursts and little ducking, or short bursts and long ducking.
- **MeleeBrawler**, **MeleeTrained**, **MeleeDuelist** - `MobMeleeReact` at three skill levels. A brawler reacts late
  and mostly guards. A duelist reacts fast, parries, dodges, clashes, feints and punishes openings.

Notes on single families:

- **Zombies, Risen, Silicons, Constructs** - dormant, through their Undead or Construct body. Three zombies attack
  at once. Silicons and Constructs never go past their leash.
- **Livestock** - matched by prototype (cow, goat, pig, chicken, duck, goose), not by faction, so pets and other
  `Passive` animals keep their original root task. Its `roots` adds `IdleCompound`, the root task the three birds
  run, to the ones it may replace.
- **Stalkers** - the `Xeno` faction mobs that are not hive xenos, such as spiders.
- **Bosses, Companions, Neutrals** - not converted. They keep their original root task.
- **MercenaryMedics, SyndicateMedics** - the mercenary paramedic and the Syndicate naval medics. They take their
  soldiers' traits and `Medic`.
- **MercenaryBosses, ExplorerBosses** - the mercenary captain and the explorer boss. They take their soldiers'
  traits and `Leader`.
- **Bosses, DinosaurBosses** - carry the `Leader` trait.
- **ShipCrew** - never matched. The crew system gives it to an NPC ship crewman while `wg.npc.numob_crews` is on
  (see Ships).
- **AnyUndead, AnyConstruct, AnyHumanoid, AnyAnimal** - fallbacks for a mob that matches no other family.

## Adding a mob or a family

No code is needed for any of these.

**A new mob in a faction that has a family.** Do nothing. It matches the faction's family.

**A new faction.** Add a `mobFamily` with `factions`, a `desc`, a `priority` (50 for a normal family),
`convert: true`, and one Body and one Doctrine from `mob_traits.yml`. Never list species in `parents`. Use it only for
the base prototype a whole family shares. `whitelist` matches by components or tags. A family with none of
`factions`, `parents` and `whitelist` matches every mob. `convert` only takes mobs whose root task is in a
`mobConvertRoots` list or the family's own `roots`. Mobs whose prototype is or inherits one in `exclude` keep their
stock AI, such as the rouny in Xenos.

**A family that should feel different.** Add a `mobTrait` with `layer: Doctrine` and the components it needs, then
list it on the family. Fanatic and Raider are examples made only from values. Copy the nearest one and change
numbers.

**A family with its own barks.**

- Write the lines in a new `barks/<set>.ftl`.
- Add a `mobTrait` with `layer: Tuning` and a `MobBark` whose `sets` names the file, and list it on the family. A
  humanoid with no bark trait never barks.
- A line is `numob-bark-<set>-<event>-<n>`, numbered from 1 per event. An ally's answer is
  `numob-bark-<set>-<event>-reply-<n>`. The game counts them, so an added line is used without other changes.
- The events: `contact`, `lost`, `rushed`, `gun`, `man-down`, `last-standing`, `leader-down`, `rally`, `fall-back`,
  `flee`, `hit`, `grenade`, `flank`, `no-cover`, `reload`, `dry`, `search`, `clear`, `surrender`,
  `group-surrender`, `rout`, `last-stand`, `surrendered`, `radio`, `low-ammo`, `suspect`, `target-down`,
  `target-reloading`, `target-dry`, `target-fled`, `idle`, `missing`, `warn`. The name is the `MobBarkKind` in
  kebab case.
- `man-down`, `last-standing` and `missing` lines get `{ $count }`, the allies left.
- `contact`, `lost`, `rushed`, `gun` and the `target-` events get `{ $target }` (the hostile's name as a stranger
  sees it), `{ $direction }` (compass word from the mob to the hostile) and `{ $weapon }` (the gun it holds, else
  its melee weapon, else empty). `{ $direction }` gives away where a lost hostile is, so keep it out of `lost`.
- A variant has its own lines, `numob-bark-<set>-<event>-<variant>-<n>`, used before the plain ones of that set:
  `contact-again` for a hostile the mob has called out before, and `idle-spots`, `idle-patrol`, `idle-rest`,
  `idle-wander` for the routine activity.
- `PunkBarks` is the example: punks use their own lines for the events `punk.ftl` has and the soldier lines for
  the rest.

```yaml
- type: mobTrait
  id: PunkBarks
  layer: Tuning
  components:
  - type: MobBark
    sets:
    - punk
    - soldier
```

**A family that fights or sides with another family.** List the other families in `hostileTo` or `alliedTo`. No
family uses them yet.

```yaml
- type: mobFamily
  id: Pirates
  alliedTo:
  - Punks
  hostileTo:
  - Wildlife
```

- A relation is one-way. Pirates allied to Punks do not attack punks and treat them as allies. Punks still attack
  pirates unless Punks lists Pirates too.
- The relation is with the factions the other family lists in `factions`, so it also covers a mob of those factions
  that is in another family. A family with no `factions` cannot be named.
- `alliedTo` wins over factions that are hostile. `hostileTo` only works where the factions are not friendly: two
  families in one faction, or in friendly factions, stay allies.
- Factions decide every pair that no list names.
- The server logs an error at start for a list that names a missing family, a family with no factions, or a
  hostile pair that stays friendly.

**A family that sides with players.** Give its mobs a faction that is friendly to the players' faction. The mob then
treats players as allies: it never targets one, holds fire when one is in the line, and a player who hits it does
not become a threat. It fights whatever its faction is hostile to.

**One mob that differs from its family.** Put `Numob` on its prototype with `traits:` (added on top of the family's)
or `family:` (forces a family). Or write the component value on the prototype, which wins over traits.

Check the result in game with `numob <uid>`. Before writing a family, read a live mob's faction and root task:
Faction `Xeno` also holds spiders and Fervidus life, which is why the Xenos family matches by parent only.

## Components

Every field is a YAML value with a default in the component's file under `Content.Server/_WG/Numob/`. The fields
named here are the ones worth tuning. Times are seconds, distances are tiles.

**Numob** - marks the mob.

- `traits` - adds traits on top of the family's.
- `family` - forces a family.

**MobSenses** - what the mob knows. It keeps a scored list of hostiles and picks one target. A body that is downed
or out cold is not a target.

- `alertRange`, `alertMode` - who hears of a hostile it sees. Callout: Allies in range. Witness: Allies that can see
  the caller. Allies farther off only hear through `MobComms`.
- `hearAllies` (true) - the gunfire or melee noise of a fighting ally in earshot tells the mob who that ally fights.
  Off for Undead and Hivemind.
- `lostGap` (3 s) - a mob that has not seen its hostile this long, and has a clear line to where it last saw it,
  fires the `lost` bark and stays tense.
- `calmPlanInterval` (1 on every Body trait) - seconds between plans while the mob has no hostile and no alert.
  With either it plans at its own rate, 0.45 for most mobs. 0 keeps that rate at all times.
- `idlePlanInterval` (0.1) - seconds before a mob in a fight with no plan running asks for a new one.
- `calmSmash` (false) - whether a calm mob's paths go through obstacles it has to break, such as windows. With a
  hostile or an alert a mob that smashes obstacles always may.
- `stuckTime` (6), `stuckDistance` (0.75), `stuckDetour` (30) - a walking mob that stays within `stuckDistance` for
  `stuckTime` seconds gives the walk up, and for `stuckDetour` seconds its paths go round breakable obstacles, so it
  uses the door. A `stuckTime` of 0 turns it off.
- Target score, highest wins: nearer is better, plus `visibleWeight` (0.5) for a hostile in sight, up to
  `damageWeight` (0.5) for damage it dealt, `stickWeight` (0.25) for the current target and `armedWeight` (0.15) for
  a gun or half of it for a melee weapon, minus `crowdWeight` (0.15) per ally already on it.
- `alertMemory` (20), `threatMemory` (6), `loudMemory` (20) - how long an alert lasts, how long the mob remembers
  who attacked it, and how long after a loud sound a lost hostile still raises a Loud alert.
- `hearingRange` (15, animals 12) - how far it hears a sound of loudness 1. A gunshot is 1.4, an explosion 2, a blow
  landed in melee 0.6, footsteps of a sprinting body 0.6, a reload, a round racked or a door opening 0.5. Each wall
  between, up to 3, multiplies the range by `wallHearing` (0.7). A gunshot carries 21 tiles in the open and about 15
  through one wall. A loud sound gives a Loud alert, a quiet one a Quiet alert and some awareness of who made it.
- `noPathMemory` (2 seconds) - a target the mob found no path to counts as unreachable for this long, then it tries
  again.
- `visionAngle` (200, animals 240) - the cone, centred on where the mob faces, it notices hostiles in. Anything
  within `closeRange` (2.5) is noticed whichever way it faces.
- `noticeNear` (0.3), `noticeFar` (1.2) - seconds of clear sight to notice a hostile next to it and one at the edge
  of its vision. At `suspectAt` (0.35) awareness it gets a Quiet alert, goes to look and fires the `Suspect` bark.
  Being hurt, shot at or told by an ally skips the wait.
- `tenseTime` (120), `tenseNotice` (0.6) - a mob whose search found nothing, that found a body or that lost its
  hostile is tense for this long. Its time to notice a hostile is multiplied by `tenseNotice`.
- `darkFactor`, `stillFactor`, `sprintFactor`, `downFactor` - how much faster or slower a hostile is noticed when it
  stands in the dark, stands still, sprints or lies down.
- `senseInterval` (0.5), `contactSenseInterval` (0.2) - seconds between looks when calm and when it has a hostile or
  an alert. A change it should act on, such as a new target or a hit, makes it plan again at once.
- `hostileMemory` (15) - how long a hostile is remembered.
- `intuition` (3) - how long it still knows where a hidden hostile is.
- `guardTime` - how long it stands facing the last seen spot afterwards.
- `rushSpeed`, `rushRange`, `rushHold` - when a hostile counts as rushing it.
- `glanceMin`, `glanceMax` - how often an idle mob looks at something nearby.
- `blockedWeight` - what a mob with a gun takes off a hostile it has no clear shot at, so it picks another one when
  it can.

**MobLeash** - how far the mob goes from home.

- `range` - the distance.
- `hard: true` - it ignores hostiles outside that range, also after being hurt.

**MobAim** - how the mob shoots.

- `reactionMin`, `reactionMax` - the wait before the first shot.
- `missStart`, `missEnd`, `rampTime` - the miss chance falls from the first to the second over that time.
- `missMin` (1), `missMax` (2) - how many tiles off the aim point a missed shot lands.
- `burstMin`, `burstMax`, `pauseMin`, `pauseMax` - shots in a burst, then the pause. Low on ammo, the longest burst
  is halfway between the two. On its last rounds every burst is `burstMin`.
- `pressureMissMin`, `pressureMissMax` - a mob with no turn to shoot fires to miss by this many tiles, while it has
  plenty of ammo. A shot that misses along the line of fire still hits.
- `pressureRounds` (3), `pressureCooldown` (6) - the most shots in one run of that fire, and the wait before the
  next run. In between the mob moves to cover and fires aimed shots on the way.
- `blindFireCooldown` (12) - after a burst at where a hidden hostile was last seen, the mob fires no other for this
  long, unless it sees the hostile in between. Only a mob with plenty of ammo fires at a hidden hostile at all.
- `lastAmmoFocus` (0.5) - on its last rounds the mob holds fire until its focus is this high, unless the target is
  within `closeRange`.
- `movingMiss` (0.15) - added to the miss chance while the mob walks. Gun mobs fire while they walk to cover, a
  flank point or away from a hostile.

It holds fire while an ally is in the way:

- `fireLineBody` - how close to its line of fire a living ally ahead of it blocks the shot.
- `fireLineSpread` - degrees the blocked line widens by with distance.
- `fireLineRange` - how far along the line allies are checked. An ally behind a wall does not count.
- `fireLineLead` - a moving ally counts as wider by its speed times this many seconds. It also blocks the shot when
  it will be in the line by the time the bullet arrives, even from behind a wall.
- `fireLineContact` (0.85) - an ally this close to the shooter blocks the shot whatever the angle.
- `fireLineMelee` (1.5) - an ally this close to the aim point blocks the shot whatever the angle.
- `fireLineMoveAfter` (1.5) - blocked this long, the mob reloads if its magazine is at or below `blockedReload` (on
  `MobInventory`), takes cover if it is hurt or under fire from a gun, and otherwise walks to a tile with a clear
  line.

A mob with a built-in ranged attack and no `MobAim`, such as a spitter or a ranged hivebot, holds fire the same way
with the default numbers.

**MobSquad** - the mob's squad, and turns: only some mobs may hit one target at once.

- `attackSlots` - how many.
- `slotMin`, `slotMax`, `restMin`, `restMax` - how long a turn lasts, then the rest.
- `melee: true`, `closeRange` - applies the cap to melee within that range.
- `squadRange` (20) - how near the squad's first member it joins a squad of its faction on its home grid. A member
  more than twice this from the first member, or on another map, leaves and joins a squad where it is. Squads on two
  grids never count against each other, and orders only reach members within this range.
- `flankers` (1), `suppressors` (1) - members in contact the squad sends round the side and has give covering fire.
  The nearest one and the rest hold the line, each in its own lane `laneSpacing` (2) tiles apart. Flankers go round
  opposite sides. A member hurt past `restHurt` (0.5) or with a dry gun rests and takes no turn to attack.
- `lowAmmoGun` (0.75), `lastAmmoGun` (0.4) - how much of a gun a member low on ammo, or on its last rounds, counts
  as in squad confidence. A squad short of ammo retreats sooner.
- `electLeader` (true) - a squad with no leader makes its least hurt armed member one, by giving it `leaderTrait`
  (`ElectedLeader`). A squad of fewer than `electMinSize` (2) elects nobody.
- `succession` (20) - seconds after a squad loses its leader before it elects the next one. With `electLeader` off
  the least hurt armed member only brings the leader bonus to confidence back.
- `advanceAbove` (0.5) - members may only advance while squad confidence is at least this. Caps on movers and
  advancers count the squad, not everyone near.
- `retreatBelow` (0.6), `recoverAbove` (0.75), `swapTime` (3) - below the first the squad retreats: half fall back
  firing while the other half give covering fire, then they swap. It stops at the second, or once no member has
  seen a hostile for `retreatLinger` (8).
- `routeBelow` (0.35), `surrenderShare` (0.5) - in contact and below the first, or with that share of members
  fleeing, the whole squad flees, until confidence reaches `recoverAbove` or contact is lost for `retreatLinger`.
  Once that share has surrendered, or its leader has, every member that can surrender does. Squad confidence counts
  surrendered members as fleeing ones.
- `aliveWeight`, `healthWeight`, `gunWeight`, `leaderBonus`, `fleePenalty` - the parts of squad confidence.
- `followGap` (1.2) - a walking member keeps this far from the member ahead of it. Cover picking also avoids the
  routes other members are walking.

**MobCover** - picks cover against hostiles with guns.

- `radius` - how far it searches.
- `duckMin`, `duckMax`, `duckChance` - how long it stays behind cover, and whether it ducks at all.
- `chargeDistance` (6) - a mob with no gun charges an armed target closer than this and only takes cover from one
  farther away. After a search finds no cover it does not look again for `noCoverHold` (5 seconds).
- `spreadRadius` - keeps it off allies' tiles.
- `dangerMemory` - how long it avoids tiles where an ally died.
- Paths pay extra per tile: up to 6 for the 3 by 3 block where allies died in the last 60 seconds, and 0.75, up to
  3, for each mob past the first whose path crosses the tile in its next 6 steps. A route a few tiles longer wins.
- `keepBonus`, `keepTime` - score the last picked point keeps for this long, so the mob changes point only for a
  clearly better one.
- `fireFailCooldown` (2 s) - wait before looking for a fire point again after a search finds none.
- Cover against a hostile holding a laser counts only opaque walls, since beams pass glass. A mob hit by a shooter it
  has no clear shot at takes cover.
- `fireLineWeight`, `fireLineClearance` - what a tile loses for sitting that close to an ally's line to the target.
- `clearCoverBonus` - how many tiles of extra walking a blocked mob accepts for a tile beside cover.
- `clearCooldown` - how long it waits between tries.
- `clearPathDistance` - how close to the target its path there may pass.

**MobFlank** - moves to a tile at an angle to the target.

- `idealAngle` (80), `minAngle`, `maxAngle` - the angle it wants and the range it accepts.
- `cooldownMin`, `cooldownMax` - how often.

**MobMorale** - a number from the mob's health, allies near, allies killed and incoming fire.

- `regroupBelow` - below it the mob falls back to allies.
- `fleeBelow`, `fleeMax`, `rallyTime` - below it the mob runs for up to `fleeMax`, then will not flee again for
  `rallyTime`.
- `breakStagger` (1.5) - a mob that flees only because its squad routs waits a random time up to this long, so a
  squad does not turn in the same instant.
- `safeDistance` (20) - a fleeing mob this far from its danger, with no hostile in sight, stops, uses a healing item
  if it has or sees one, and watches.
- `allyDeathPenalty`, `damagePenalty` - the two that set how brittle a family is. On a Wolfmed body the damage share
  is how close the body is to going down, so pain and blood loss count, not only raw damage.
- `canSurrender`, `surrenderBelow` (0.05), `surrenderDistance` (4) - a mob that can surrender does so below
  `surrenderBelow`, when its squad surrenders, or when it flees with a hostile in sight this close. It only
  surrenders to a hostile it sees, and it only flees or regroups from low morale while it knows of a hostile or was
  hurt lately. Soldier and
  Raider set it. Mobs with `sparesSurrendered` on their senses (the default) stop fighting it. Animals, undead and
  hive bodies have it off and keep attacking. A surrendered mob:
  - stows its held items, and throws what fits nowhere `throwDistance` (2.5) tiles to its side.
  - raises its hands (emote `WGNumobSurrender`), walks away and hides in cover.
  - pleads while a hostile is in sight, at most every 8 seconds per grid.
  - is left alone by mobs that spare it.
- `lastStandHits` (2), `lastStandWindow` (6) - a fleeing or surrendered mob hit this often in this time fights to the
  death: it never flees, regroups or surrenders again and re-arms from its bag.
- `squadWeight` (0.3) - morale gained at full squad confidence and lost at none.
- A fleeing mob runs away from every hostile it knows of, not only the nearest.

A fleeing mob shows a yellow `!` beside its head, and a surrendered one a white figure with its hands up to the
right of its head (`MobMoraleSignal`, the only part of numob the client sees with the overlay off).

**MobOrder** - light squad orders between allies.

- `range` - how far orders reach.
- `supportTime` - one ally gives covering fire this long when a mob flanks, approaches or reloads. The nearest ally
  that can is picked. One low on ammo counts as `lowAmmoPenalty` (6) tiles farther, and one on its last rounds is
  never picked.
- `advancers` - how many mobs walk to a hidden target. The rest hold.
- `waitMin`, `waitMax` (5 to 8) - a mob that finds no tile to fire from waits in cover this long while another goes
  first.

**MobSearch** - what happens after the target is lost.

- `searchersLoud` (3), `searchersQuiet` (1) - how many mobs search. The rest watch.
- `durationMin`, `durationMax` - how long.
- `headingWeight` (4), `headingMemory` (5) - search points along the way the target was running when it was lost
  are searched first. A quiet search walks, a loud one runs. A hurt member, or one with a dry gun, watches.

**MobKeepDistance** - a mob with a gun backs off from a hostile closer than `distance`, firing as it goes.

- The distance comes from the gun the mob holds, through `MobEngageRange` (on every humanoid):
  - Shotguns and wide guns are Close, two-handed guns with a tight spread Long, a gun whose round explodes
    Explosive, the rest Medium.
  - `closeMin`, `mediumMin`, `longMin`, `explosiveMin` - the distance per kind, scaled by `distance` against 3.
  - `closeBand` (4) to `explosiveBand` - how far out it looks for cover to fire from. A mob already inside its
    band with a clear shot fires from where it stands.
  - An explosive round is never fired at a target closer than `explosiveMin`.
- `standDistance` (1.5) - a visible hostile this close is never hidden from. The mob backs off firing, and when it
  has nowhere to go it stands and fires until its gun is empty. 0 turns it off.
- `standLeave` (1) - seconds the hostile has to stay past `standDistance` before the mob goes back to its other rules.

**MobHeavyAttack** - in melee the mob winds up heavy attacks from the MeleeCombat module, with the same warning
wedge a player's has. It needs `WGMeleeCombatant`, which the Humanoid trait adds to a mob that lacks it. A heavy
swing hits everything in its arc, so the mob does not start one with an ally in the arc, and drops it if an ally
steps in before the release. A downed ally counts here, since the swing still hits it.

- `chance` (0.3), `guardChance` (0.7) - the chance each time `cooldown` ends, against an open and a guarding target.
- `cooldown` (4 seconds, 2.5 on the Humanoid trait) - time between tries. A try waits until the weapon is ready and
  the target in reach.
- `safeTime` (0.5), `frontArc` (120), `crowdRange` (2) - against a target that does not guard, a try also waits
  for a moment the windup is unlikely to be broken: the target is exposed, attack-locked, out of stamina, looks
  away by more than the arc, or its weapon is not ready for this many seconds. Another hostile the mob sees within
  the crowd range blocks the try.
- `abortMargin` (0.75) - the windup is dropped when it ends with the target this far past the swing's reach.
- `feintShare` (0.35) - how far into a windup a feint breaks it off.

While it winds up the mob turns to its target, and the blow lands whether or not its melee task is still running.

**MobMeleeFootwork** - how the mob moves between its attacks. Out of reach of a moving target it steers `leadTime`
(0.4) seconds ahead of it.

- `style` - Circle: stays in reach and circles the target (Soldier, Fanatic, Raider). Lunge: waits out of reach,
  darts in to attack and pulls back (Predator, Hive, Pack, Territorial).
- Circle: `holdFraction` (0.8) - share of the weapon's range kept between swings. `pressureFraction` (0.6) - the
  share kept against a target that guards or is exposed, with no switching of sides. `windupFraction` (0.6) - share
  of its swing's reach the mob closes to while it winds up a heavy attack. `flipMin`, `flipMax` (1.5, 3.5) - seconds
  before it picks a side again.
- Lunge: `standoff` (1.6) - share of the weapon's range it waits at. `retreatTime` (0.8) - seconds it pulls back
  for after an attack. `lungeMin`, `lungeMax` (0.3, 1.2) - the wait before the next attack. `flinchChance` (0.5) -
  chance to pull back from a target whose heavy attack can no longer be stopped.

A mob with no `MobMeleeFootwork`, such as the undead, walks in and swings.

**MobMeleeReact** - a mob in melee answers what its target does. It looks every `interval` (0.05 s) at a hostile
it sees within `range` (3.5) and inside its front `seeArc` (180), and does nothing with a gun in hand. It comes
from the MeleeBrawler, MeleeTrained and MeleeDuelist traits. A humanoid without it only raises guard.

- A heavy windup at the mob: after `reactMin` to `reactMax` (0.3 to 0.55 s) it makes one answer picked by weight.
  `guard` (1) raises guard. `parry` (0) raises guard `parryLead` (0.15 s) before the blow lands. `stepBack` (0)
  backs out to the target's reach plus `stepMargin` (0.5). `dodge` (0) backs off and uses the dodge move. `clash`
  (0) starts a heavy attack of its own, or guards when it can't. Guard and distance last `linger` (0.4 s) past the
  windup.
- An opening: the target is exposed, vulnerable, attack-locked, out of stamina, or ended a heavy windup within
  `punishWindow` (0.8 s). The mob starts a heavy attack with `punishChance` (0.5).
- A guarding target: a heavy attack started on it is a feint with `feintChance` (0).
- `restAbove`, `restBelow` (70, 40) - at the first stamina damage the mob backs off to `restRange` (2) times the
  target's reach, and comes back at the second. 0 turns it off.
- Each answer is a decision: `MeleeGuard`, `MeleeParry`, `MeleeStepBack`, `MeleeDodge`, `MeleeClash`,
  `MeleePunish`, `MeleeFeint`, `MeleeRest`.

**MobPullBack** - decides when a mob that would fall back with its squad, regroup or flee fights on instead, and
when one that pulled back comes back. The Animal and Humanoid traits add it. The squad retreat and the morale
states ask it, so a mob that stays counts as Steady.

A mob stays for `standTime` (8 s) when:

- a hostile it sees is within `contactRange` (2.5) and moves at least `outrunFactor` (0.9) times as fast as it does.
- it has nowhere to flee to.
- it took `hurtHits` (2) hits within `hurtWindow` (6 s) while pulling back.
- after `gainTime` (4 s) of pulling back it is less than `minGain` (2) tiles farther from the threat.

A mob comes back, and can't pull back again for `returnHold` (10 s), when:

- no hostile is left that it knows of.
- an ally within `helpRange` (8) fights a hostile in contact range and the mob has `helpHealth` (0.5) of its health.
- `reinforced` (2) more allies are near it than when it pulled back.
- after `minAway` (5 s) it has `recoverHealth` (0.6) of its health and a loaded gun or none.

A squad only retreats in waves when a member has a loaded ranged weapon (`retreatNeedsGuns` on `MobSquad`), and its
retreat ends at once when no member knows of a hostile. Each stay or return is a decision (`PullBackStay`,
`PullBackReturn`, with the reason as its score) and is counted per family in `numob stats`.

**MobDifficulty** - on a mob, a grid or a map (first found, in that order) when numob starts on the mob. 1 is normal.

- `aim` - higher divides aim reaction, the miss ramp time and burst pauses.
- `awareness` - higher divides time to notice, time between looks and awareness decay. It multiplies hearing range,
  vision range, vision angle (up to 360), alert range, hostile memory and search length.
- `tactics` - higher divides flank cooldowns, the back-off distance and the morale levels the mob regroups and flees
  at. It multiplies cover candidates, attack slots, advancers and heavy attack chance. In `MobMeleeReact` it
  divides the reaction time and multiplies every answer weight but guard, the punish chance and the feint chance.
- `toughness` - divides the damage the mob takes.
- `tier` - a `mobDifficultyTier` prototype that sets the four: Easy, Normal, Hard or Brutal
  (`Resources/Prototypes/_WG/Numob/mob_difficulty.yml`). A part set on the component wins over the tier.
- `difficulty` - the value of every part that neither the component nor the tier sets.

**MobDoorUse** - opens doors on its path.

**MobItemUse** - picks up and uses healing items and throws grenades found within `searchRange`. It looks in the
mob's hands, then what it wears, then the floor, then supply points. A healing item only counts when it treats
something the mob has: a damage type, bleeding or low blood. From a stack on the floor or in storage the mob takes
one.

- `supplyRange` (30) - how far the mob goes to a supply point, in a straight line. 0 turns supply points off.
- `reachRange` (1.5), `reachCheckTime` (10) - the item, restock and refill searches check that the mob has a route
  ending within the first of an item it does not carry. An item with no route is skipped for `seekRejectTime`, and a
  route found is trusted for the second, in seconds.
- `seekTries` (3), `seekRejectTime` (120) - a mob that sets off for the same item this many times in a row without
  getting it, such as an item it has no route to, skips that item for this many seconds. For an item in a supply
  point it skips the whole supply point.

**Supply points** (`MobSupplySystem`) - the storage a mob takes healing items, ammo, guns and grenades from when it
needs them and is out of a fight: no hostile known, no alert and no hit taken within `threatMemory`.

- Every locker, crate and anchored storage on a grid counts. The list for a grid is made once, the first time one
  of its mobs needs something, so storage built later is not on it.
- A mob only uses the ones on its home grid, or on the grid it stands on when it has no home.
- It walks to the storage, opens it, which puts the contents of a locker or crate on the floor, takes the item and
  leaves the storage open.
- It unlocks a locked storage on its home grid. A mob with no home leaves locked storage alone.

**MobAid** - treats an ally that is down or dead and can't help itself, from the Soldier and Raider traits. The mob
uses the item on the ally the way a player does, so the game's own healing and defibrillator rules apply.

- An ally in crit, or down on a Wolfmed body, gets a healing item that treats its damage.
- A dead ally is brought back with a defibrillator. When its damage is too high for the shock, the mob first heals
  the body to `reviveMargin` (5) under its death threshold, and only when a defibrillator is there for afterwards.
  A defibrillator needs both hands: the gun goes into a bag, or onto the floor when no bag takes it, and comes back
  out when the visit ends, however it ends. `gunAwayTime` (30 s) on `MobInventory` is the longest it stays away.
  A defibrillator with no charge is not taken.
- A mob that is down or has surrendered treats nobody.
- `range` (12) - how far the mob looks for an ally. `checkInterval` (1 s) - time between two looks.
- `medic` - a medic goes at once. Others wait `deferTime` (3 s), so a medic in the squad takes the ally first. One
  mob treats one ally at a time: the ally is reserved for `seekClaimTime` (3 s) while a mob is on its way, renewed
  at each look, and for `claimTime` (20 s) once it treats.
- With no fight on the mob may fetch the item from the floor or a supply point. In a fight it only uses what it
  carries, and only when the ally and the way to it are out of every known hostile's sight.
- `maxTries` (12), `retryDelay` (1 s), `giveUpTime` (60 s) - after that many uses on one ally, or visits that
  find it out of reach, the mob leaves it alone for the give-up time. The same after `seekTries` (3) starts in a
  row that never reach the ally.
- `revive` (true) - whether the mob uses a defibrillator at all. `revivable` (true) - the mob itself does not turn
  unrevivable when it dies, so allies and players can shock it. It stays uncloneable.

**MobLoot** - once no hostile is sensed, the mob gathers items into its own bags. The items stay on the mob. Two
traits add it, and no family has either: `Looter` takes from bodies only, `Scavenger` from bodies, the floor and
storage, with a limit per kind of item.

- `wants` - what it takes, most wanted first. Each entry has a `whitelist` and a `max`, the number the mob carries
  before it stops wanting that kind. A stack counts as one. With no room left, the mob drops the bagged item it
  wants least, if it wants it less than the new one. It never drops weapons or ammo.
- `bodies` (true) - a dead, downed or surrendered body in sight that is not an ally, searched hands first.
  `interval` (1.5 seconds) is the least time per item and `maxItems` (6) the most it takes from one body. With
  `stripTime` (true) an item the body wears or holds takes as long as a strip of it, and the body's owner gets the
  strip warning.
- `floor` (false) - loose items in sight.
- `storage` (false) - supply points on its home grid within `storageRange` (30), looked through every
  `storageScanInterval` (10 seconds).
- `range` (8) - how far it looks for a body or a floor item, every `scanInterval` (2 seconds).

**MobInventory** - replaces the mob's built-in gun with a kit from `mob_kits.yml`.

A kit (`mobWeaponKit`) has:

- `glove` - the marker item. `mobs` - mob prototypes that get the kit with no marker item.
- `weapon` - the gun the mob holds when its loot gives it none. `ammo`, `spares` - what it loads and how many spares.
- `offhand` - an item for the other hand. `sidearm` - a second weapon stowed in a bag.
- `keepMarker` - leaves the marker item on the mob.

The component has:

- `supplies` - items put in the mob's bags when it is armed, each with an `amount` and a `chance`. Mercenaries and
  Syndicate get a bandage and a gauze at a chance, punks a gauze. The in-hand items of the mob's loadout, which a
  simple mob drops at its feet because it has no hands yet, are stowed at the same time.
- `extraSupplies` - more items for the bags, for a trait that adds to another trait's `supplies` (Medic).
- `markerSlots` - the slots checked for the marker item (gloves, then neck).
- `lootSlots`, `bags` - the loot bundles in these slots are rolled into real bags. A loot roll leaves out the weapon
  the kit already gave.
- `stowSlots` - spare magazines and the sidearm go into the bags made from loot bundles, then the items worn in
  these slots (back, belt).
- `earlyReload` (0, most `RealWeapons` traits set 0.34) - reloads before empty when no ally is reloading.
- `reloadAnyway` (2.5) - a mob with no cover to reload in reloads in the open after this long.
- `lowAmmo` (0.5), `lastAmmo` (0.2) - the mob counts the rounds in its gun and the rounds it carries for it once a
  second. At or below the first share of the most it has had it is Low, at or below the second it is on its Last
  rounds, and with none it is Dry. A gun that recharges is always Plenty.
- `restockCooldown` (10) - a mob that is Low or worse and finds no ammo to fetch, or no ammo box to fill up from,
  looks again after this long.
- `refillAt` (Last) - the ammo state at or past which a mob in a fight refills from an ammo box before its gun is
  empty.

What a mob with a kit does:

- It reloads from spare magazines and drops the gun on death.
- The magazine it takes out, and anything in its other hand when it needs that hand, goes into a worn bag or a
  spare slot. When neither takes it, a magazine drops to the floor and anything else is kept to drop on death, like
  loot that did not fit.
- With a gun that is empty or at `refillAt` and no loaded spare it walks to an ammo box whose rounds fit, carried
  or in sight, takes the box in hand and uses it on the magazine in the gun, or on the gun itself when it takes
  loose rounds (revolver, shotgun, bolt rifle). The box then moves its rounds over one at a time. When the refill
  ends the box goes into a bag or a spare slot.
- Low on ammo and with no hostile, alert or threat, it fetches ammo for its gun from the floor within `searchRange`
  or from a supply point, and puts it in a bag or a spare slot. With no magazine or loose round to fetch it takes
  an ammo box whose rounds fit. A mob that put its dry gun away fetches ammo for that gun the same way.
- With none to fetch it fills up from an ammo box that fits: the gun or its magazine first, then the magazines it
  carries, emptiest first. A dry gun it put in a bag is taken out again for this.
- The ammo state shows on the overlay's gun line and is what `MobAim`, `MobSquad` and `MobOrder` read. The
  `LowAmmo` bark fires when the state gets worse.
- With no ammunition left it draws the kit's `sidearm`, a melee weapon. The empty gun goes into a worn bag, or stays
  in the other hand when none takes it.
- With no gun it can fire, it picks up a loaded one from its bag or the floor, its own included.
- A gun that takes one round in an item slot, such as a crossbow, is loaded from the ammunition the mob carries.
- A gun that recharges is never empty and needs no `ammo`.

**MobHive** - from the Hivemind trait (Xenos, Flesh, Silicons). Every hive body of one faction on one grid is one
mind. There is no node body, and the hive ends with its last body. A body still has to notice a hostile with its own
eyes. Once one does, the hive knows it with no delay and no call. The hive never sends every body:

- `bodiesPerHostile` (2), `gunBonus` (1) - bodies sent at one hostile, counting bodies already fighting it.
- `maxCommitted` (6), `maxShare` (0.4) - most bodies fighting or sent at once, and most share of the live bodies.
  Sent bodies are the nearest awake ones that are free and not badly hurt. The rest hold, braced.
- The local shout is off (`alertRange` 0). A held body that hears a sound or half-sees something doesn't go to look.
  The hive sends one scout there instead. After a fight it sends `scouts` (2) to where it last fought, within
  `trailTime` (60 s).
- `withdrawHurt` (0.6) - a fighting body hurt past this is pulled back (it flees) once a fresh body can take its
  place. No body flees, regroups or surrenders on its own.
- `withdrawShare` (0.6) - after losing this share of its most bodies the whole hive pulls back for `retreatTime`
  (20 s), then only ambushes: it sends nobody and bodies fight only what they see.
- The HiveStrike trait (Xenos, Flesh) adds `MobPack` with `tell` (0.6 s): once the sent bodies are in their slots
  they hold facing the target for the tell, then rush together.

**MobComms** - reports a hostile to allies out of earshot, from the Radio trait (Syndicate, Mercenaries, Pirates,
Marines, Explorers) or the HiveCall trait (Constructs). A report sends only the nearest few
allies and braces the rest, so one mob can't pull a whole base.

- `kind` - Radio: allies on the same map, after `delay` (1.5 s) with a radio bark and click. If the caller stops
  fighting in that time the report is lost. A radio jammer near the caller or an ally blocks it. Hivemind: allies on
  the caller's grid only, at once, silent, not jammed.
- `range` (Radio 80, Hivemind 40), `cooldown` (15, 10 s) - reach and time between two reports from one mob.
- `responders` (2, 3) - allies one report sends. Only awake allies that aren't fighting, alerted, fleeing or
  surrendered can go. An ally with no player in its pause range (`npc.player_pause_distance`, 32) is asleep and
  would not move, so it is only braced.
- `netCap` (4, 5) - most allies sent toward one hostile at once across every report. A sent ally counts until its
  alert runs out and while it still fights that hostile, so reports can't chain into a rush.
- `braceTime` (20 s) - allies that hear but aren't sent stay put and notice hostiles at once.

**MobBark** - barks on 33 events. `sets` lists the bark sets it speaks from, the first with lines for an event wins.
The Humanoid body sets the events but names no set. The Animal body has no set and barks with emote sounds only.

- `events` - per event: `priority` (1), `cooldown`, `remember`, `sound`, `emote`. `emote` plays that emote's sound
  from the mob's own `Vocal` sounds, with no chat text. An event with a sound or emote needs no lines.
- `cooldown` (6 s) - between two barks from one mob. A bark of a higher priority than the last one skips it.
- `areaRange` (6), `areaGap` (1.5 s), `kindCooldown` (4 s) - after a bark, mobs within the range stay quiet for the
  gap unless their bark has a higher priority, and don't repeat that event for the kind cooldown (an event's own
  `cooldown` replaces it).
- `hearRange` (12) - no bark without a player this close. Ghosts count.
- `replyDelayMin`, `replyDelayMax`, `replyRange` (8) - after the delay the nearest ally in range that is awake, in
  the fight, not fleeing or surrendered and off its own cooldown answers from its own sets.
- `remember`, `seenMax` (8) - an event with `remember` keeps its target. A later bark of that event about the same
  target uses the `again` variant.
- `idleMin` (40 s), `idleMax` (0, off) - a calm mob says an `idle` bark this often.
- `voicePitchMin`, `voicePitchMax` (0, off) - a mob with a `SpeechVoice` gets one pitch from this range, so the
  Voice module speaks its barks to players who have the voice on.

`MobSenses` `fledSpeed` (3.5), `fledRange` (5), `fledHold` (10 s) decide when the hostile counts as running away
for `target-fled`. `MobSquad` `missingDelay` (30 s) is how long a calm squad takes to say `missing` about a member
that died with no ally near and whose body nobody has found.

**MobWary** - one component behind Prey, Herd, Territorial and Warn.

- `reaction` - Flee or Fight.
- `fears` - the factions it reacts to.
- `noticeRange`, `reactRange`, `panicRange`, `runDistance`, `holdTime` - the distances and the wait.
- `patience` - for Fight, how long a mob it fears may stay.
- `warns` - the mob leaves the factions it fears alone until it fights, even where its own faction is hostile to
  them. It says a `warn` bark at the mob it fears, again every `warnInterval` (4 s). It attacks when that mob
  comes inside the react range, is still in the notice range after `patience`, hurts it, or (`shotsProvoke`)
  fires a gun in its sight. Allies in alert range join. One that leaves is forgotten, and the next visit gets the
  full warning again.
- `rushScale` (1.5) - react range multiplier while the threat charges the mob.
- `groupScale` (0.85), `groupFloor` (0.5) - react range multiplier for each ally within notice range, and the least
  it shrinks to. A herd lets a threat come closer than a lone animal does.
- `darkScale` (1.5) - react range multiplier for a threat that stands in the dark.
- `homeScale` (0.03), `homeMax` (0.5) - react range added per tile the mob is from its leash home, as a share, and
  the most it adds.

A fleeing mob first tries points its threat can't see, such as behind a wall, then runs straight away. The root
task sets how many it tries (`hiddenPaths`, 3).

**MobHazard** - the mob stays off tiles that would hurt it and leaves one it stands on: the entities and tile
effects of its `set` (a `mobHazardSet`), fire, bad air and a tile where its surroundings just hurt it. A burning mob
on a safe tile rolls to put itself out. Animals, humanoids and constructs have it.

- `explosives` (false, true on Humanoid, Construct and `KnowsExplosives`) - tiles within `blastRange` (3.5) of a
  primed explosive that lies loose count as hazards. One still in a hand counts for nothing.

**MobWindowCare** - a humanoid does not shoot, grenade or smash a window with air on one side and vacuum on the
other. Under attack (`suppression` above 0.05) it fires through one. `enabled: false` turns it off, as Suicidal does.

**MobPack** - members take places on a ring around the target and rush together.

- `shadowRange`, `spread` - the ring's distance in tiles, and the degrees between members.
- `minAllies`, `shadowTime` - they rush once this many allies are in place, or after this long.
- `tell` (0, HiveStrike 0.6 s) - once all are in place they hold for this long, then rush together.

**MobHerd** - wander and flight favour staying near allies. `range` (20), `cohesion` (3).

- `alignment` (1) - how strongly a wandering member walks the way its herd is moving.
- `followShare` (0.4) - when this share of the herd is moving, a standing member stops waiting and sets off too.

**MobLurk** - a member with few allies beside it hides out of the target's sight and waits.

- `maxAllies` - the most allies it may have beside it.
- `range`, `notice` - it hides between these distances from the target and attacks within `range`.
- `patience` - it also attacks after this long, when hurt, or when allies arrive.
- `letPass` (false) - with more than one hostile known, it lets the first come within `range` and attacks when a
  second one does. No trait sets it.

**MobLeader** - raises the morale of allies.

- `range`, `steady` - allies within range get `steady` added to morale.
- `deathPenalty`, `enrage: true` - allies that see it die take the penalty, or with `enrage` gain it.

**MobDormant** - stands still until it sees a hostile itself, is hurt or hears a loud sound.

- `wakeDelay` - how long before it acts.
- `wakeLoudness` (1) - how loud a loud sound must be to wake it. A gunshot is 1.4, a melee fight 0.6. 0 turns waking
  by sound off.
- `resetAfter`, `homeRange` - after this long with nothing known it walks back to within `homeRange` of its home,
  and goes still there.

**MobHaunt** - a calm mob spends time at the idle spots of its home grid. The `Humanoid` trait has it: humanoids
stand by fires, sit on chairs and benches and rest in beds. The spots of a grid are listed once, the first time one
of its mobs looks for one.

- `uses` - the kinds of idle spot. Each has a `whitelist`, a `pose`, `seats` (how many mobs use one spot at a time),
  `stayMin` and `stayMax` in seconds, and `cooldown`, how long a mob stays away from a spot it just left.
- `pose` - `Stand` puts the mob beside the spot, facing it. `Sit` buckles it onto an anchored seat. `Lie` buckles it
  into an anchored bed, where it rests. A seat or bed a player is in is left alone.
- `range` - how far from the mob a spot may be.
- `calmTime` - how long it waits after it last saw a hostile. It also waits out any alert and its guard time.

While it waits at a spot or between two wander walks, the mob turns every 4 to 10 seconds: to the spot, to an ally
within 3 tiles or to a random side. A seated or resting mob gets up the moment its plan changes, so a hostile, an
alert or a hit has it on its feet at once.

A resting mob hears a loud sound of `restWakeLoudness` (`MobSenses`, 1) or more and gets up `restWakeDelay`
(2 seconds) later, alerted to where the sound came from. Quiet sounds, such as footsteps and suppressed guns, don't
wake it.

**MobPatrol** - walks to the area of `areaSize` tiles that no mob of its grid has walked for longest. The walked
areas are shared by the grid, so patrolling allies cover different ground. An area with a door, a supply point or
a seat ages twice as fast. The `Humanoid` trait has it, and the `Patrol` trait adds it to any other mob.

**MobRoutine** - the cycle of activities a calm mob repeats. `cycle` lists them in order, each with an `activity`
and its `minutes`. Each mob starts at a random point of the cycle, so part of a group sits, part patrols and part
rests at any time. The `Humanoid` cycle is Spots 6, Patrol 4, Spots 6, Rest 4.

- `Spots` - stands by and sits on idle spots, and wanders when none is free.
- `Patrol` - patrols, for a mob with `MobPatrol`.
- `Rest` - rests in a bed. With no free bed it does what `Spots` does.
- `Wander` - wanders.

A mob with no routine uses idle spots first, then patrols, then wanders.

A calm mob walks to its idle spots, on patrol and when it wanders (`walk: true` on those picks in the root task). It
runs once it has a hostile, an alert or a hit within `threatMemory`.

Finding things while calm: every 2 seconds a calm mob looks for the body of an ally that died with no awake ally
within 15 tiles. On seeing one it is alerted, tells its allies and a search starts. A body is found once. A
patrolling mob also looks at the airlocks within 5 tiles. One that stands open for 8 seconds draws the mob over,
and the mob closes it.

Three traits are on no family and are for single mobs, listed under `traits` on the mob's `Numob`: `Patrol`,
`Aggressive` and `Cautious`. `KnowsExplosives` is only on `ShipCrew`.

## Home areas

A home area is a box on a grid that a group of mobs belongs to, such as a base. A mob with `area: true` on its
`MobLeash` is leashed to its home area instead of to the range round its home. The Humanoid body has it on, with
`margin: 12` and `stray: 8`, so a humanoid on its own may go 20 tiles from its home along an axis. Animals, undead
and constructs keep the range.

How a home area is made:

- The first time a mob of a grid asks for its home area, the homes of every mob on that grid with `area: true` are
  grouped. Two homes are in one group when the mobs share a faction and the homes lie within `link` tiles of each
  other, directly or through other homes of the group. The home area of a group is the box round its homes, grown by
  `margin` tiles on every side.
- A mob that gets its home later joins the home area of its faction that its home lies in. With none, it gets a
  home area of its own round its home.
- The home areas of a grid are made once and kept until the grid is deleted. Homes do not move, so neither does a
  home area.

The marker `WGNumobAreaMarker` sets a home area by hand. Every mob with `area: true` whose home lies in the box
round the marker gets that box as its home area, whatever its faction. `size` on the marker's `MobAreaMarker`
(30 by 30) is the width and height of the box in tiles, centred on the marker. Nothing needs a marker. Placing or
deleting one makes the home areas of its grid again.

The fields, all on `MobLeash`:

- `area` (false) - the leash is the mob's home area.
- `stray` (4) - how many tiles past the edge of its home area the mob may go.
- `link` (10) - how close two homes lie to share a home area.
- `margin` (6) - how far the home area reaches past the homes of its mobs. A mob on its own gets a box of 12 by 12
  tiles round its home.
- `range` still has to be above 0, since 0 turns the whole leash off. A mob with no home area, such as one whose
  home is not on a grid, uses `range`.

What follows the home area:

- The leash. Wander and patrol picks, searches, the hard leash, the return of a dormant mob and staying awake away
  from home all ask the leash, so they all use the home area.
- Patrols. A patrolling mob covers the whole home area. Each patrol area is indoors when at least half its tiles lie
  under a roof, else outdoors. A pick that ends in the other kind from the one the mob walked to last wins over any
  pick of the same kind, so a mob with both in reach takes turns. A grid with no roof data counts as indoors
  everywhere, and the pick goes by age alone.
- Idle spots. A mob with a home area only picks idle spots inside its leash.

`MobAreaSystem.IsInArea` tells whether a position lies in a mob's home area. The overlay shows the box as `Area`,
in the grid's coordinates.

## Cvars and commands

- `wg.npc.numob` (default true, server only) - off, every mob with `Numob` goes back to its original root task. A
  mob with a kit puts the kit gun away and gets its built-in gun back, and draws the kit gun again when the cvar goes
  back on.
- `wg.npc.numob_difficulty` (default 1, server only) - the difficulty of mobs with no `MobDifficulty` on them,
  their grid or their map.
- `wg.npc.numob_convert` (default false, server only) - on, mobs of a family with `convert: true` are converted as
  they spawn. Only simple mobs are converted. Mobs on `Fauna*`, `WGRemade*` or crew root tasks keep theirs. A mob
  with `WGCrew` is never converted, whatever its family or root task.
- `wg.npc.numob_crews` (default false, server only) - on, NPC ship crews run numob with the `ShipCrew` family (see
  Ships).
- `wg.npc.numob_overlay` (default false, client only, needs the Debug admin flag) - on, every mob with `Numob` within
  20 tiles of you gets a box above its head:
  - Line 1 - its family and traits.
  - Line 2 - its state: Asleep, Wary, Morale with its value and suppression, last stand, Dormant, Awake or Returning
    home.
  - One line each, when it applies: the branch and running task, its target with distance and seen or hidden, its
    hive, its comms state (reporting, responding or braced), its alert, its awareness, how long it stays tense, that
    it may not back off, its gun with rounds, ammo state and `dry` or `blocked by ally`, ducking or no cover found,
    its squad with role and confidence and retreating, surrendered or routing, its attack slot, its order and its
    home area.
  - The last lines - its 5 newest decisions with score and age in seconds.
- `wg.npc.numob_plan_early_exit` (default true, server only) - on, a mob's planner stops as soon as it lands on the
  branch of the plan the mob is already running, since that plan would be thrown away. Off, every plan is worked out
  in full, as upstream does. Turn it off to compare.
- `wg.npc.numob_path_death_cost` (2), `wg.npc.numob_path_death_cap` (6), `wg.npc.numob_path_death_memory` (60) -
  server only. Path cost added per ally death on a tile, the most one tile adds, and the seconds a death counts.
- `wg.npc.numob_path_crowd_cost` (0.75), `wg.npc.numob_path_crowd_cap` (3), `wg.npc.numob_path_crowd_nodes` (6) -
  server only. Path cost added per other mob whose path crosses a tile, the most one tile adds, and how many tiles
  ahead on each path count. A cost of 0 turns that part off.
- `numob <uid>` - what a mob got and what it decided lately.
- `numob barks` - prints per bark event how often it was said and how often it was dropped by the mob's cooldown,
  the area, no player in range or no lines, then resets the counts. Replies are not counted.
- `numob stats` - prints the work numob did since the last call, then resets the counts: plans requested, kept and
  dropped, point and cover picks, path requests, rays, shots, shots at a hidden or deliberately missed target, and
  bullets that struck a mob.
  Below them it prints melee counts per family: heavy attacks started, hurt, stopped, whiffed, dropped, broken,
  lapsed and feinted, each `MobMeleeReact` answer, the pull backs and flinches of lunging mobs, and melee damage
  dealt and taken.
  The same counts go to Prometheus as `wg_numob_events_total` by kind, with `wg_numob_awake`.
- `numobdemo [seed] [vessel] [event] [family]` - builds a vgroid on a new map with convert on, puts a ship beside it
  and moves you onto the ship. Takes about 3 minutes. Arguments go in any order. The defaults are a random seed,
  Guppy, `BluespaceDungeonBasalt` and the vgroid's own mobs. A family swaps every vgroid mob for a random arena spawner
  mob of that family, on the same spot.
- `numobcrew board|fight|clear` - sets up a ship crew test. `board` spawns a crewed ship to board and a kitted ship
  for you, `fight` two crewed ships with orders to attack each other, `clear` removes them. Arguments name the
  vessels, the crew profiles, a boarding rule (`warn`, `ignore`, `hostile`) and `stock`, which leaves the crews off
  numob.

Each mob keeps its last 16 decisions. Read them in View Variables on the `Numob` component under `Log`. A
`FriendlyHit` decision on the shooter, and a line in the server log, mark every hit on an ally.

## Tracing

The trace writes one line to the server log, on the sawmill `numob.trace`, each time a mob does something. Off, it
costs nothing.

`wg.npc.numob_trace` (default false, server only) turns it on for every mob with `Numob`. The kinds of line:

- `decision` - each decision as it is recorded, with its place and score.
- `plan` - the plan's root branch in brackets (its number and first task), then what happened: `start`, `step`
  with every step passed since the last line, `replaced` by another plan, `ended` or `stopped early`.
  Steps count from 1.
- `senses` - the target and whether it is seen or hidden, and the alert kind, when either changes.
- `hurt` - damage the mob took by type, then who dealt it, with `ally` when an ally dealt it.
- `state` - which of asleep, dormant, tense and fleeing apply, when that changes.

A line holds the time in seconds, the mob's net entity id, its prototype, its family, the kind and the detail:

```
812.4 4312 MobMercenary Mercenaries plan [46 MobFindRestock] start step 2/4 MobFindRestock>MoveTo
812.9 4312 MobMercenary Mercenaries plan [46 MobFindRestock] stopped early at step 2/4 MoveTo
```

A plan that stopped early failed a step or lost its place to nothing better. One that ended reached its last
step, though that step may still have failed.

A `-` stands for nothing: no family, no plan, no target, no alert or no state. Turning the trace on writes each
mob's current plan, senses and state once.

## The arena

The arena is `/Maps/_WG/Numob/numob_arena.yml`, loaded with `loadmap` and `mapinit`. Its mobs are spawner markers
(`mob_spawners.yml`), and the map (`NumobConvertMap`) converts them whatever `wg.npc.numob_convert` is set to.

The rooms are sealed and one tile apart, in rows from south to north:

- The start room, the mercenary scenes Squad and Choke, the zombies and the viscerators.
- Hall, Dead end, Items (guns, ammo, melee, grenades and healing on the floor), an open field and the dinosaurs.
- Eleven humanoid bases of 30 by 25 tiles: Mercenaries, Punks, Cultists, Explorers, Syndicate, Pirates, Marines,
  Wizards, VoidShades, Squatters and the experimentation victims. Each has beds, seats, a fire, lockers and crates
  with guns, ammo and healing items, airlocks on its own power, and items on the floor.
- The livestock, then the alien, construct and animal rooms.

## Ships

- Ship crews (`WGCrew`, root task `WGCrewCompound`) are never converted by family. Numob takes the simple mobs that
  stand on a hull with no crew job.
- While `wg.npc.numob_crews` is on, the crew system gives each crewman it spawns numob with the `ShipCrew` family.
  Crew sent to take people alive keep their own AI. The crew's own rules still decide who is fought.
- `MobShipCrew` (trait `ShipCrew`) - a crewman with a hostile keeps his weapon out and loaded, checked every
  `readyInterval` (0.5 s). The crew looks at what the ship needs every `surveyInterval` (5 s), turns to damage that
  has lasted `repairReaction` (20 s), and tries repairs it gave up on again after `repairRetry` (30 s).
- `MobEva` (trait `ShipCrew`) - a crewman fetches and wears the pressure gear aboard (suit, helmet, tank, magboots,
  jetpack) when the crew is alerted to a hostile ship, at battle readiness or when the ship is damaged
  (`dressOnAlert`, `dressOnBattle`, `dressOnDamage`). The roles in `suitFirst` get the suits first. With
  A tank goes in suit storage, and a rifle worn there moves to his hand (`toHand`). With
  `returnGear` he puts gear from storage back once the ship has been safe for `returnDelay` (60 s).
- A mob remembers where it saw, heard or lost a hostile as a world position. `MobCarrySystem` moves those positions
  with the ship each tick the ship moves or turns, for points that lie on that ship.
- Gunfire is only heard from a shooter with a body, so ship cannons and turrets alert nobody.
- A mob with no grid under it cannot path unless it flies. A mob with `MobLeash` counts every tile of another ship as
  outside its leash.

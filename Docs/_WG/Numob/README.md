# Numob

Numob is Wolfgate's shared NPC AI. A mob's family decides how it behaves: Soldiers use cover and shoot in turns, a
pack surrounds its prey, zombies stand still until they see a hostile. None of that is written per mob.

It runs in game today. Every NPC ship crewman is a numob mob of the `Crew` family (`always: true`), so numob runs on
any server with crew, whatever the cvars say. JudgeLine, NpcDialogue and NpcIntents command numob mobs; NpcCrew,
NpcIntents, Traders, CavernEncounters and Remade run their jobs through `IMobJob`; ship crews build their breaks and
chores from the errand nodes. Simple mobs are only converted while `wg.npc.numob_convert` is on. The arena map holds a
room for each family.

The name stays `Numob` for the module, its cvars and commands, and the shared parts keep the `Mob` prefix, since in
SS14 a mob is any living thing. Modules that build on it (NpcCrew) keep their own names and reach it through its
events, commands and jobs; numob never refers to them.

## Glossary

- **Numob** - this system. Its main system, component, cvars, commands and files are named `Numob` or `numob`.
  The other parts keep the shorter `Mob` prefix (`MobSenses`, `mobFamily`, `mob_traits.yml`).
- **Simple mob** - a mob whose original root task is in a `mobConvertRoots` list, such as `SimpleHostileCompound`.
- **Root task** - the HTN task a mob runs (`rootTask` on its `HTN` component). Numob's default root task is
  `WGNumobCompound`; a family can name its own with `root`.
- **Original root task** - the root task on the mob's prototype. A mob goes back to it when numob is switched off.
- **Branch** - one entry of a root task: preconditions, then the tasks to run when they all pass.
- **Subtree** - a named `htnCompound` in `numob.yml` that a root task's branch runs, such as `WGNumobBoltCompound`.
  The roots share them.
- **Requirement** - a component an HTN node needs. A branch with a node whose requirement the mob lacks never runs.
- **Family** - a `mobFamily` prototype. It says which mobs it matches and which traits they get.
- **Trait** - a `mobTrait` prototype: a list of components with values.
- **Layer** - the slot a trait fills: Body, Doctrine, Ability or Tuning.
- **Convert** - numob swaps a simple mob's root task to its numob root task as the mob spawns.
- **Hostile** - an entity the mob knows about and its faction is hostile to.
- **Target** - the one hostile the mob has picked to fight.
- **Held hostile** - one the mob knows and tracks but never picks as its target: a module's rule only lets it cover
  the hostile (crew bracing), or enough of its squad already go after it unseen (`MobSquad.hunters`).
- **Threat** - whoever last hurt the mob. For a mob with `MobWary`, what it is watching or running from.
- **Ally** - a living mob of the same or a friendly faction.
- **Group** - the side a mob fights for on the grid it serves (`MobGroupKey`): its leash home grid and its lowest
  faction ID, unless its family names another, as crew name their crew and their post's grid. `MobGroupSystem` is
  the one registry: squads, hives, grenade cooldowns and comms nets all group by it, and it re-derives each mob's
  key every second, so a mob whose faction, post or crew changes moves to its new group.
- **Squad** - the mobs of one group that stand within `squadRange` of its first member. Each member has a role in a
  fight: Line, Flank, Suppress, Rest, or in a retreat FallBack and Cover.
- **Squad confidence** - one value from 0 to 1 per squad: members alive, their health, guns against the hostiles'
  guns, a leader alive and members fleeing.
- **Awareness** - how far a mob is from noticing a hostile it can see or hear, from 0 to 1. At 1 the hostile is known.
- **Difficulty** (WIP) - one multiplier from `MobDifficulty` or a cvar. 1 is normal, higher is harder.
- **Alert** - a position the mob has not seen a hostile at itself. Contact: an ally sees a hostile there. Loud: a
  gunshot or a hit came from there. Quiet: the target was lost there.
- **Asleep** - paused because no player is in range (`npc.pause_when_no_players_in_range`). Every NPC does this.
- **Dormant** - standing still until it sees a hostile, because the mob has `MobDormant`.
- **Home** - the spot where the mob stood when numob started on it.
- **Built-in gun** - the gun component on the mob's own body.
- **Kit** - a `mobWeaponKit` prototype: the weapon, ammunition, off-hand item and sidearm that replace the built-in gun.
- **Marker item** - the worn item that names a mob's kit.
- **Decision** - one entry in a mob's log of what it chose to do.
- **Bark** - a short spoken line.

## Where everything is

- `Resources/Prototypes/_WG/Numob/mob_families.yml` - the families. Start here.
- `Resources/Prototypes/_WG/Numob/mob_traits.yml` - the traits a family lists.
- `Resources/Prototypes/_WG/Numob/numob.yml` - the default root task `WGNumobCompound` and the subtrees the roots
  share. Content developers do not edit it.
- `Resources/Prototypes/_WG/Numob/family_roots.yml` - root tasks for families that run only some of the branches.
- `Tools/_WG/Numob/editor/` - the behaviour editor, and `Tools/_WG/Numob/numob_nodes.json` the node schema it reads.
- `Resources/Prototypes/_WG/Numob/mob_kits.yml` - the kits.
- `Resources/Locale/en-US/_WG/Numob/barks/` - the bark sets, one `.ftl` per set.
- `Resources/Prototypes/_WG/Numob/mob_spawners.yml` - one spawner marker per mob, used by the arena.
- `Resources/Maps/_WG/Numob/numob_arena.yml` - the arena map.
- `Content.Server/_WG/Numob/` - the components, the systems, and under `HTN/` the preconditions and operators the
  root task uses.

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
5. The mob's root task is swapped to its family's `root`, or to `WGNumobCompound` when the family names none. Each
   branch needs components, so a mob only does what its traits gave it.

Code never checks which family a mob is in. If two families must differ, they differ in a value.

Run `numob <uid>` in the console to see what a live mob got: Family, traits, root task, whether it is asleep, and a
count of its recent decisions.

## Families that exist

Each family in `mob_families.yml` has a one-sentence `desc`.

| Family | Body | Doctrine | Kit | Converted |
|---|---|---|---|---|
| Crew | CrewBody | Soldier, without SoldierMorale | crew's own | no, NpcCrew adds `Numob` |
| Mercenaries | Humanoid | Soldier + SoldierMorale | yes | yes |
| Explorers | Humanoid | Soldier + SoldierMorale | yes | yes |
| Syndicate | Humanoid | Soldier + SoldierMorale | yes | yes |
| Pirates | Humanoid | Soldier + SoldierMorale | yes | yes |
| Marines | Humanoid | Soldier + SoldierMorale | yes | yes |
| Wizards | Humanoid | Soldier + SoldierMorale | no | yes |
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
| AnyHumanoid | Humanoid | Soldier + SoldierMorale | no | no |
| AnyAnimal | Animal | Predator | no | no |

What each doctrine does:

- **Soldier** - holds cover, shoots in turns, flanks. Its own `MobMorale` only tracks suppression and pins it into
  cover; the `SoldierMorale` ability adds regrouping, fleeing, surrender and the squad's rout. Every Soldier family
  but Crew lists both.
- **Raider** - Soldier with brittle morale. Bold in numbers, runs when allies drop, comes back. A doctrine of its own,
  morale included.
- **Fanatic** - all come when one sees a hostile. Never takes cover or runs.
- **Hive** - a lone one ambushes. Xenos also have the Hivemind trait (see `MobHive`).
- **Pack** - surrounds the target, then all rush together.
- **Predator** - hunts alone and breaks off when badly hurt.
- **Territorial** - warns an intruder, then attacks.
- **Herd** - ignores players, runs together from predators and attackers.
- **Prey** - freezes, then runs from anyone.
- **Suicidal** - adds nothing. The mob presses in and never retreats.

Notes on single families:

- **Zombies, Risen, Silicons, Constructs** - dormant, through their Undead or Construct body. Three zombies attack
  at once. Silicons and Constructs never leave their home area.
- **Livestock** - matched by prototype (cow, goat, pig, chicken, duck, goose), not by faction, so pets and other
  `Passive` animals keep their original root task. Its `roots` adds `IdleCompound`, the root task the three birds
  run, to the ones it may replace.
- **Stalkers** - the `Xeno` faction mobs that are not hive xenos, such as spiders.
- **Bosses, Companions, Neutrals** - not converted. They keep their original root task.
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

**A family with its own barks.** Write the lines in a new `barks/<set>.ftl`, then add a `mobTrait` with
`layer: Tuning` and a `MobBark` whose `sets` names the file, and list it on the family. A humanoid with no bark trait
never barks. Lines are numbered from 1 per event, `numob-bark-<set>-<event>-<n>`, and an ally's answer is
`numob-bark-<set>-<event>-reply-<n>`. The game counts them, so an added line is used without other changes. Events
are kebab case: `contact`, `lost`, `rushed`, `gun`, `man-down`, `last-standing`, `leader-down`, `rally`, `fall-back`,
`flee`, `hit`, `grenade`, `flank`, `no-cover`, `reload`, `dry`, `search`, `clear`. `ManDown` and `LastStanding`
lines get `{ $count }`, the allies left. `PunkBarks` is the example: punks use their own lines for the 4 events
`punk.ftl` has and the soldier lines for the rest.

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

**A family that only does some things.** Give it a `root` in `family_roots.yml` that lists only the branches it uses,
copied from `WGNumobCompound` in the same order. Every root follows the layer order written at the top of
`numob.yml`: reflex (hazards, commands that forbid the fight), survival (dormant, wary, morale), combat, duty, idle.
Each layer is a shared compound, so a root is built from them rather than copies:

- `WGNumobOpeningCompound` runs `WGNumobHazardCompound` (rolling out a fire, walking out of a hazard),
  `WGNumobStandDownCompound` and `WGNumobMoveNoFightCompound` (a move or retreat with `fight: false`).
- `WGNumobClosingCompound` runs `WGNumobCommandGoalCompound` (a command's move, or its hold once there) and
  `WGNumobQuietCompound` (investigate, search, return, guard, glance, idle).

`WGNumobLivestockCompound` is the example: it starts with the opening and ends with the closing. A root that must
read one of these its own way takes the parts it wants, as the crew's does. A closing branch the family can't run
just never plans. Each branch keeps its preconditions and runs a subtree. At startup `NumobRequirementsSystem` logs an
error for each branch the family's traits can't run, naming the node and the missing component.

**A family with no other brain.** `always: true` keeps its members on numob with `wg.npc.numob` off. The Crew family
has it, since crew fight only through numob's combat.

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
- `hearingRange` (15, animals 12) - how far it hears a sound of loudness 1. A gunshot is 1.4, an explosion 2, a blow
  landed in melee 0.6, footsteps of a sprinting body 0.6, a reload, a round racked or a door opening 0.5. Each wall
  between, up to 3, multiplies the range by `wallHearing` (0.7). A gunshot carries 21 tiles in the open and about 15
  through one wall. A loud sound gives a Loud alert, a quiet one a Quiet alert and some awareness of who made it.
- `noPathMemory` (2 seconds) - a target the mob found no path to counts as unreachable for this long, then it tries
  again.
- `visionAngle` (200, animals 240) - the cone, centred on where the mob faces, it notices hostiles in. Anything
  within `closeRange` (2.5) is noticed whichever way it faces.
- `noticeNear` (0.3), `noticeFar` (1.2) - seconds of clear sight to notice a hostile next to it and one at the edge
  of its vision. At `suspectAt` (0.35) awareness it gets a Quiet alert and goes to look. Being hurt, shot at or told
  by an ally skips the wait.
- `darkFactor`, `stillFactor`, `sprintFactor`, `downFactor` - how much faster or slower a hostile is noticed when it
  stands in the dark, stands still, sprints or lies down.
- `senseInterval` (0.5), `contactSenseInterval` (0.2) - seconds between looks when calm and when it has a hostile or
  an alert. Every awake numob mob looks from `MobSensesSystem`'s update; preconditions and operators only read what
  the last look left (`Sense` changes nothing). A change it should act on, such as a new target or a hit, makes it
  look and plan again at once.
- `visibilityHold` (0.4) - whether its target is in sight must stay changed this long before the mob plans again
  for it, so a target flickering in a doorway doesn't replan it every look. A new target, or one seen for the first
  time, replans at once.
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
- `burstMin`, `burstMax`, `pauseMin`, `pauseMax` - shots in a burst, then the pause.
- `pressureMissMin`, `pressureMissMax` - a mob with no turn to shoot fires to miss by this many tiles.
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
- `squadRange` (20) - how near the squad's first member it joins a squad of its group. A member more than twice this
  from the first member, or on another map, leaves and joins a squad where it is; one whose group changes joins a
  squad of its new group. Squads of two groups never count against each other, and orders only reach squad mates
  within this range.
- `memory` (10) - the squad shares what its members see: each hostile a member sees is kept with where and when, and
  every member knows it there, as told, for this long after (`MobSensesSystem.Recall`). The squad forgets it after
  its longest member memory.
- `flankers` (1), `suppressors` (1) - members in contact the squad sends round the side and has give covering fire.
  The nearest one and the rest hold the line, each in its own lane `laneSpacing` (2) tiles apart. Flankers go round
  opposite sides. A member hurt past `restHurt` (0.5) or with a dry gun rests and takes no turn to attack.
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
- What the whole squad does combines its members' own numbers, whoever joined first: it retreats, routs and
  surrenders by its most cautious member (the highest `retreatBelow`, `routeBelow` and `recoverAbove`, the longest
  `retreatLinger`, the lowest `surrenderShare`), and takes the members' mean for the rest (`swapTime`, `flankers`,
  `suppressors`, `laneSpacing` and the confidence weights). What one member does alone, such as its turns, its rest
  and `advanceAbove`, keeps its own.
- `followGap` (1.2) - a walking member keeps this far from the squad mate ahead of it. Cover picking also avoids the
  routes squad mates are walking.

**MobCover** - picks cover against hostiles with guns.

- `radius` - how far it searches.
- `rays` (160), `enoughHidden` (8) - a search scores every tile by distance, allies and danger first, then checks
  sight lines best first: at most `rays` of them, and none after `enoughHidden` tiles are found hidden from the main
  threat. Whether a tile is free, unclaimed and safe is only asked of the tiles it reaches. Tile hazard answers are
  cached per mob for the tick (`MobHazardSystem`), so the wider second pass and the path checks ask again for free.
- `MobTacticsSystem.PickFallBackPoint` runs the same cover search against one named hostile, for a mob that falls
  back by its own rules: no cooldown, and a miss leaves no trace on the mob.
- `duckMin`, `duckMax`, `duckChance` - how long it stays behind cover, and whether it ducks at all.
- `chargeDistance` (6) - a mob with no gun charges an armed target closer than this and only takes cover from one
  farther away. After a search finds no cover it does not look again for `noCoverHold` (5 seconds).
  That hold, and the cover-search cooldowns a planning pass records, are memos of a failed search, so the planner
  doesn't repeat a search it just lost; they change no decision on their own.
- `spreadRadius` - keeps it off allies' tiles.
- `dangerMemory` - how long it avoids tiles where an ally died.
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
- Morale can sink below zero, so a `regroupBelow` or `fleeBelow` of 0 or less turns that state off, as the Soldier
  doctrine without SoldierMorale (the crew) has them. A rout or a hive pulling a body back still makes it flee.
- `safeDistance` (20) - a fleeing mob this far from its danger, with no hostile in sight, stops, uses a healing item
  if it has or sees one, and watches.
- `allyDeathPenalty`, `damagePenalty` - the two that set how brittle a family is. On a Wolfmed body the damage share
  is how close the body is to going down, so pain and blood loss count, not only raw damage.
- `canSurrender`, `surrenderBelow` (0.05), `surrenderDistance` (4) - a mob that can surrender does so below
  `surrenderBelow`, when its squad surrenders, or when it flees with a hostile in sight this close. It puts its held
  items in its bag or a spare slot, throws what fits nowhere `throwDistance` (2.5) tiles to its side, raises its
  hands (emote `WGNumobSurrender`), then walks away and hides in cover. It stays surrendered and keeps pleading
  ("I give up!") while a hostile is in sight, at most every 8 seconds per grid. Other mobs stop
  fighting it. SoldierMorale and Raider set it.
- `lastStandHits` (2), `lastStandWindow` (6) - a fleeing or surrendered mob hit this often in this time fights to the
  death: it never flees, regroups or surrenders again and re-arms from its bag.

A fleeing mob shows a yellow `!` beside its head, and a surrendered one a white figure with its hands up to the
right of its head (`MobMoraleSignal`, the only part of numob the client sees).

Squad orders - light orders between allies, on `MobSquad` with `orders: true` (Soldier and Raider set it).

- `orderRange` - how far orders reach for a mob in no squad. In a squad they reach squad mates within `squadRange`.
- `supportTime` - one ally gives covering fire this long when a mob flanks, approaches or reloads.
- `advancers` - how many mobs walk to a hidden target. The rest hold. An advancer moves from tile to tile hidden
  from the target. Once none is closer, as against the wall of the room it is in, it paths straight at the target,
  through doors. A target seen only through glass counts as hidden.
- `waitMin`, `waitMax` (5 to 8) - a mob that finds no tile to fire from waits in cover this long while another goes
  first.

**MobSearch** - what happens after the target is lost.

- `searchersLoud` (3), `searchersQuiet` (1) - how many mobs search. The rest watch.
- `durationMin`, `durationMax` - how long.
- `headingWeight` (4), `headingMemory` (5) - search points along the way the target was running when it was lost
  are searched first. A quiet search walks, a loud one runs. A hurt member, or one with a dry gun, watches.

**MobKeepDistance** - a mob with a gun backs off from a hostile closer than `distance`, firing as it goes.

- The distance comes from the gun the mob holds, through `MobEngageRange` (on every humanoid): `closeMin`,
  `mediumMin`, `longMin`, `explosiveMin`, scaled by `distance` against 3. Shotguns and wide guns are Close,
  two-handed guns with a tight spread Long, a gun whose round explodes Explosive, the rest Medium. The matching
  `closeBand` (4) to `explosiveBand` sets how far out it looks for cover to fire from. A mob already inside its band
  with a clear shot fires from where it stands. An explosive round is never fired at a target closer than
  `explosiveMin`.
- `standDistance` (1.5) - a visible hostile this close is never hidden from. The mob backs off firing, and when it
  has nowhere to go it stands and fires until its gun is empty. 0 turns it off.
- `standLeave` (1) - seconds the hostile has to stay past `standDistance` before the mob goes back to its other rules.

**MobHeavyAttack** - in melee the mob winds up heavy attacks from the MeleeCombat module, with the same warning
wedge a player's has. It needs `WGMeleeCombatant`, which the Humanoid trait adds to a mob that lacks it. A heavy
swing hits everything in its arc, so the mob does not start one with an ally in the arc, and drops it if an ally
steps in before the release. A downed ally counts here, since the swing still hits it.

- `chance` (0.3), `guardChance` (0.7) - the chance each time `cooldown` ends, against an open and a guarding target.
- `cooldown` (4 seconds) - time between tries.

**MobMeleeFootwork** - circles while fighting in melee. Out of reach of a moving target it steers `leadTime` (0.4)
seconds ahead of it.

**MobDifficulty** (WIP, unfinished: what it scales and by how much is not settled) - on a mob, a grid or a map
(first found, in that order) when numob starts on the mob. 1 is normal.

`difficulty` is one multiplier. Higher divides aim reaction, the miss ramp time, burst pauses, time to notice, time
between looks, flank cooldowns, the back-off distance and the morale levels it regroups and flees at. It multiplies
cover candidates, search length, hostile memory, attack slots, advancers and heavy attack chance.

**MobMorale** gains `squadWeight` (0.3) at full squad confidence and loses it at none. A fleeing mob runs away from
every hostile it knows of, not only the nearest.

**MobDoorUse** - opens doors on its path.

**MobItemUse** - picks up and uses healing items, and grenades found within `searchRange`.

**Grenades** (`MobGrenadeSystem`, task `MobGrenadeOperator`) - a mob throws a grenade it carries, or one it picked up,
at a hostile it lost sight of `minUnseen` seconds ago, to the tile nearest where it last saw it that has a clear line
to it, so the blast reaches round the corner. It shouts its `grenade` bark (or a plain line) first, keeps the
landing outside its own blast and clear of anyone it spares, leaves `minFuse` on the fuse when it lands, checks again
before letting go, and keeps its side from hunting into the blast (`BlastHeld`). One throw per group per grid every
`groupCooldown` seconds; the group is the mob's faction. Families change who throws, at whom and whom it spares through
`MobGrenadeAttemptEvent`, `MobGrenadeTargetsEvent` and `MobGrenadeSpareEvent`, as the crew do.

**MobInventory** - replaces the mob's built-in gun with a kit from `mob_kits.yml`.

- `markerSlots` - the slots checked for the marker item (gloves, then neck). A kit can also list the mob's prototype
  under its own `mobs`. `keepMarker` on a kit leaves the marker item on the mob.
- `lootSlots`, `bags` - the loot bundles in these slots are rolled into real bags. A loot roll leaves out the weapon
  the kit already gave.
- `stowSlots` - spare magazines and the sidearm go into the bags made from loot bundles, then the items worn in
  these slots (back, belt).
- `earlyReload` (0, most `RealWeapons` traits set 0.34) - reloads before empty when no ally is reloading.
- `reloadAnyway` (2.5) - a mob with no cover to reload in reloads in the open after this long.

`MobInventorySystem` is split by job: `.Kit` arms the mob on spawn, `.Guns` answers gun state, `.Reload` finds ammo
and reloads, `.Hands` stows and wields. The gun and hand primitives need no `MobInventory` on the mob, and the crew
use them too: `GetAmmo` (a pump gun's spent shells and a bolt-action's spent chambered case don't count), `Rack`
(cycles a pump gun, closes an open bolt or works it to clear an empty or spent chamber, without toggling the wield),
`ClearSpent`, `IsFull`, `Wield` (frees a hand by stowing, never by dropping) and `Unwield` (frees the hand on the
same tick). The ammo and ammo-box searches pass their limits to `MobItemUseSystem` in the `MobItemQuery`
(`MinRounds`, `AmmoFor`), which the candidate event carries to the handlers.

What a mob with a kit does:

- It reloads from spare magazines and drops the gun on death.
- The magazine it takes out, and anything in its other hand when it needs that hand, goes into a worn bag or a
  spare slot. When neither takes it, a magazine drops to the floor and anything else is kept to drop on death, like
  loot that did not fit.
- With an empty gun and no loaded spare it walks to an ammo box whose rounds fit, carried or in sight, and refills
  the magazine in the gun one round at a time.
- With no ammunition left it draws the kit's `sidearm`, a melee weapon. The empty gun goes into a worn bag, or stays
  in the other hand when none takes it.
- With no gun it can fire, it picks up a loaded one from its bag or the floor, its own included.
- A gun that takes one round in an item slot, such as a crossbow, is loaded from the ammunition the mob carries.
- A gun that recharges is never empty and needs no `ammo`.

**MobHive** - from the Hivemind trait (Xenos, Flesh, Silicons). Every hive body of one group is one mind. There is no node body, and the hive ends with its last body. A body still has to notice a hostile with its own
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
- Each body is pulled back by its own `withdrawHurt`. The hive's own numbers combine its bodies' as a squad's do:
  the lowest `withdrawShare`, the longest `retreatTime`, and the mean of the rest.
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
  alert runs out and while it still fights that hostile, so reports can't chain into a rush. The net is the
  caller's group: only allies of its group hear a report, and only they count against the cap.
- `braceTime` (20 s) - allies that hear but aren't sent stay put and notice hostiles at once.

**MobBark** - barks on 24 events. `sets` lists the bark sets it speaks from, the first with lines for an event wins.
An ally answers from its own sets. `events` sets `urgent` (skips the mob's own cooldown) and `cooldown` (replaces
the per-grid cooldown) per event. The Humanoid body sets these but names no set.

**MobWary** - one component behind Prey, Herd and Territorial.

- `reaction` - Flee or Fight.
- `fears` - the factions it reacts to.
- `noticeRange`, `reactRange`, `panicRange`, `runDistance`, `holdTime` - the distances and the wait.
- `patience` - for Fight, how long an intruder may stay.

**MobPack** - members take places on a ring around the target and rush together.

- `shadowRange`, `spread` - the ring's distance in tiles, and the degrees between members.
- `minAllies`, `shadowTime` - they rush once this many allies are in place, or after this long.
- `tell` (0, HiveStrike 0.6 s) - once all are in place they hold for this long, then rush together.

**MobHerd** - wander and flight favour staying near allies. `range` (20), `cohesion` (3).

**MobLurk** - a member with few allies beside it hides out of the target's sight and waits.

- `maxAllies` - the most allies it may have beside it.
- `range`, `notice` - it hides between these distances from the target and attacks within `range`.
- `patience` - it also attacks after this long, when hurt, or when allies arrive.

**MobLeader** - raises the morale of allies.

- `range`, `steady` - allies within range get `steady` added to morale.
- `deathPenalty`, `enrage: true` - allies that see it die take the penalty, or with `enrage` gain it.

**MobDormant** - stands still until it sees a hostile itself or is hurt.

- `wakeDelay` - how long before it acts.
- `resetAfter`, `homeRange` - after this long with nothing known it walks back to within `homeRange` of its home,
  and goes still there.

**MobHaunt** - an idle mob walks to an anchored object, stands by it facing it, then picks another spot.

- `range`, `whitelist` - which objects count.
- `calmTime` - how long it waits after it last saw a hostile.

**MobPatrol** - walks between areas of `areaSize` tiles it has not visited lately. No family uses it yet. Add the
`Patrol` trait.

Three traits are on no family and are for single mobs, listed under `traits` on the mob's `Numob`: `Patrol`,
`Aggressive` (longer bursts, shorter pauses, rarely ducks) and `Cautious` (short bursts, ducks nearly every time and
for longer).

## Cvars and commands

- `wg.npc.numob` (default true, server only) - off, every mob with `Numob` goes back to its original root task,
  except the members of a family with `always: true` (the crew). A
  mob with a kit puts the kit gun away and gets its built-in gun back, and draws the kit gun again when the cvar goes
  back on.
- `wg.npc.numob_difficulty` (WIP, default 1, server only) - the difficulty of mobs with no `MobDifficulty` on them,
  their grid or their map.
- `wg.npc.numob_convert` (default false, server only) - on, mobs of a family with `convert: true` are converted as
  they spawn. Only simple mobs are converted. Mobs on `Fauna*`, `WGRemade*` or crew root tasks keep theirs. A mob
  with `WGCrew` matches the `Crew` family, which never converts: crew get `Numob` from NpcCrew whatever this cvar
  says.
- `wg.npc.numob_overlay` (default false, client only, needs the Debug admin flag) - on, every mob with `Numob` within
  20 tiles of you gets a box above its head. Line 1 is its family and traits. Line 2 is its state: Asleep, Wary,
  Morale with its value and suppression, and Dormant, Awake or Returning home, each only when the mob has it. Then
  one line each, when it applies: what it is doing (the branch and the running task), its target with distance and
  seen or hidden, its alert, its awareness, its gun with rounds and `dry` or `blocked by ally`, ducking or no cover
  found, its squad with role and confidence, its attack slot and its order. The last lines are its 5 newest
  decisions with score and age in seconds.
- `numob <uid>` - what a mob got and what it decided lately.
- `numobdemo [seed] [vessel] [event] [family]` - builds a vgroid on a new map with convert on, puts a ship beside it
  and moves you onto the ship. Takes about 3 minutes. Arguments go in any order. The defaults are a random seed,
  Guppy, `BluespaceDungeonBasalt` and the vgroid's own mobs. A family swaps every vgroid mob for a random arena spawner
  mob of that family, on the same spot.

Each mob keeps its last 16 decisions. Read them in View Variables on the `Numob` component under `Log`. A
`FriendlyHit` decision on the shooter, and a line in the server log, mark every hit on an ally. Numob's own
decisions are the `MobDecisionKind` names; another module logs its own under a name of its choosing with the string
overload of `NumobSystem.Log`, without adding to the enum.

## The arena

```
> loadmap 60 /Maps/_WG/Numob/numob_arena.yml
> mapinit 60
```

Each room's mobs stand on spawner markers (`mob_spawners.yml`) and the map converts them whatever
`wg.npc.numob_convert` is set to.

- **Squad** - Three mercenaries of mixed types.
- **Choke** - Five mercenaries, one with a knife and one with a machete.
- **Hall** - Four mercenaries.
- **Dead end** - One assault specialist.
- **Items** - One pistol mercenary, healing items and a grenade.
- **Camp** - Four mercenaries around a bonfire.
- **Raiders** - Six punks.
- **Fanatics** - Four blood cult zealots, two with melee weapons and two ranged.
- **Undead** - Eight wreck zombies.
- **Construct** - Three viscerators.
- **Hive** - A burrower, two drones, praetorian, queen, ravager, two runners and a spitter.
- **Dinosaurs** - Thirteen dinosaurs of all ten types.
- **Pasture** - Four cows and three mice.
- **Explorers** - Two with guns, two with melee weapons.
- **Syndicate** - A deckhand, an engineer, an operator and a medic.
- **Pirates** - Three PDV guardsmen.
- **Marines** - Four TSFMC marines.
- **Wizards** - Four mages.
- **Squatters** - Two dwellers and two choir hands.
- **Outlaws** - Three experimentation victims.
- **VoidShades** - Four shades.
- **Monolithic** - Two goloms, a gestalt and a hell locust.
- **Risen** - Three necromorphs and two temple skeletons.
- **Constructs** - Three hivebots, a grim forged and an iron crab.
- **Argocytes** - Two swipers, two crawlers and an enforcer.
- **FaunaPacks** - Three giant spiders and two diyaab.
- **Wildlife** - A space bear, a space kangaroo, two ticks and a carp.
- **CavernHorrors** - A blind crawler, a cavern echo and a lamplighter.
- **Flesh** - Four flesh creatures.
- **FaunaPredators** - A panther, a samak, a viper and a basilisk.
- **Cats** - Three cats and three mice.
- **Stalkers** - A snake, an ember viper, a cinder spider and a laser raptor.
- **FaunaTerritorial** - A tahca, a hakhma beetle and a croaker lord.

## Ships

- Ship crews (`WGCrew`) are numob mobs of the `Crew` family (traits `CrewBody` and `Soldier`), added by
  `WGCrewNumobSystem` in NpcCrew. Numob alone decides for them: crew code configures it through trait values, events
  and jobs, and never picks targets, adds or strips combat components or branches inside steering (the guard test
  `WGCrewTest.CrewCodeLeavesCombatAndSteeringToNumob` checks this). Their root stays `WGCrewCompound`, which takes
  numob's hazard and command layers (`WGNumobHazardCompound`, `WGNumobMoveNoFightCompound`,
  `WGNumobCommandGoalCompound`) and fights only through `WGNumobCombatCompound`.
  - Perception and targets are numob's. The crew's rules (`WGCrewWeaponSystem.Assess`, through
    `MobSenseHostilesEvent`) filter which hostiles numob keeps, add those the crew's sources name (marked hostiles,
    the shared alert, radio sightings, an attack command) and hold the ones a crewman may only brace for
    (`MobKnownHostile.Held`): numob tracks a held hostile but never makes it the mob's target. What crewmates saw
    reaches a crewman through the squad's memory; a radio report is placed where it put the hostile
    (`WGCrewComponent.RadioSightingsAt`). How many go after an unseen hostile is the squad's `Hunters`, set from the
    crewman's skill; the rest hold it.
  - Skill reaches numob in `WGCrewNumobSystem.ApplySkill`, when traits apply and at every sense pass: `MobAim` miss
    chances, `MobMorale` base, whether and how often `MobItemUse` treats his own wounds mid-fight (veterans and
    elites, once a minute), `MobSquad.Hunters`, and `MobInventory.Bottomless` for a crewman whose ammunition never
    runs out.
  - `CrewBody` zeroes morale's regroup and flee and the squad's retreat and rout, so numob never makes a crewman run
    or give up: a losing crew musters (`WGCrewMusterSystem`) and a ship's surrender is a stand-down command
    (`WGShipSurrenderSystem`). They take cover when suppressed and get out of fire and
    bad air (`MobHazard`), stopping short of a tile that would hurt them while not fighting.
  - Reloads are numob's (`MobReloadOperator`, magazines in slots and webbing included); a dry gun is stowed through
    `MobStowGunEvent`, which the crew answer by holstering it into its slot and drawing the next loaded weapon. A
    crewman with no weapon in hand or slot picks up a gun, else a melee weapon (`WGNumobFindGunCompound`,
    `WGNumobFindMeleeCompound`). Semi-automatic fire keeps a person's pace (`MobAim.SemiAutoInterval`).
  - Their allies (`MobAllyCheckEvent`) are those their own weapons spare (`WGCrewFriendlyFireSystem.IsCrewAlly`), so
    they hold fire for an authorized visitor and shoot a hostile one whatever his faction. Kit, jobs, the medic and
    shelter for crew who never fight stay the crew's.
- A crewman who turns zombie stops being crew: `WGCrewSystem` takes off every NpcCrew component before numob picks
  his family, so he becomes a Zombie, or a plain upstream zombie when numob doesn't run that family.
- Every system that makes a mob hostile to someone claims it in `MobAggroSystem` under its own key (`numob-alert`,
  `numob-wary`, `numob-command`, `crew-alert`, `crew-security`, `crew-struck`, `crew-rally`, `crew-breaking`,
  `npc-intent`, `judgeline`), with an optional expiry. The hostility lasts while any claim does, so the numob alert
  running out doesn't end what the crew's alert or boarding security still holds. Hostility from before the first
  claim, or an unexpired retaliation memory, is never taken away; hostility something untracked dropped while claims
  last is put back on the same tick.
- A mob remembers where it saw, heard or lost a hostile relative to the grid under that point when it was recorded,
  or to the map off a grid (`NumobSystem.Anchor`, read back with `NumobSystem.ToMap`), so the point moves, turns and
  jumps with that ship, a docked partner included, whether the mob is awake or not. Remembered directions (the lost
  hostile's heading and velocity, a search's heading) are kept in the same grid's frame. A point whose grid was
  deleted, or that ended on another map than the mob, reads as nullspace and is forgotten.
- Gunfire is only heard from a shooter with a body, so ship cannons and turrets alert nobody.
- A mob with no grid under it cannot path unless it flies. A mob with `MobLeash` counts every tile of another ship as
  outside its leash.

## Commanding mobs

A director, an event or an admin tool commands a numob mob through `MobCommandSystem`, the one channel from
outside. This is separate from the squad orders (`MobSquadSystem`), which are the squad's own suppress and advance
calls.

- `Command(mob, MobCommand)` takes one of `MobCommand.MoveTo`, `Retreat`, `Hold`, `Follow`, `Attack` or `StandDown`,
  and `CommandAll` takes a group. A command replaces the one before it, and the mob drops its plan on the next
  update: HTN would keep a walk to the old point over a new plan through the same branches. The same command again
  only renews its duration and issuer. False when the mob can't take it: numob not running it (off, or a family
  numob doesn't run), no HTN, dead, or a point or target that is not valid.
- `fight` says whether the mob fights on the way (a retreat doesn't). `duration` ends the command after that long,
  and `issuer` names who gave it, so `Clear(mob, issuer)` only clears that issuer's own command.
- A move or retreat ends once the mob is there, and the point becomes its leash home, so it stays instead of
  walking back. A hold makes its point home too once the mob gets there, and goes on, so a hard leash doesn't blind
  it to hostiles round the point. A move, retreat or hold whose point on the mob's grid has had no path for 3 s fails. Follow ends
  when the target is gone, or dies if it is a mob, so a drone or vehicle can be followed too. An attack makes the
  target known to the mob and claims it hostile (`MobAggroSystem`, `numob-command`) until it is down, then releases
  the claim; a target that hit the mob keeps an alert claim as long as any attacker's would. Stand down releases the
  mob's alert aggro and holds its fight.
- `priority` (`MobCommand.Director` 0, `Encounter` 10, `Surrender` 100): a running command refuses another issuer's
  of lower priority, and `Command` returns false. An equal or higher one, or any from the same issuer, replaces it.
  Ship surrender stands crews down at `Surrender`; JudgeLine sends its guards at `Encounter`.
- `MobCommandEndedEvent` is raised on the mob with the kind, issuer and why it ended (`Done`, `Expired`,
  `Replaced`, `Cleared` or `Failed`).
- A command wakes a dormant mob and keeps it awake until it ends.

A root reads commands with `MobCommandPrecondition` (`kinds`, and optionally `fight` and `atGoal`), and walks with
`WGNumobCommandMoveCompound` (`MobPickCommandPointOperator`, then `MoveToOperator`) or stays with
`WGNumobCommandStayCompound`. Put a stand down, and a move or retreat with `fight: false`, near the top, above the
fight, and gate the fight with `MobCommandPrecondition` `fight: true`, so a move that can't plan doesn't fall through
to it. Put the other moves and holds below the fight, so the mob fights on the way. `WGNumobStandDownCompound` and
`WGNumobMoveNoFightCompound` (both in `WGNumobOpeningCompound`) and `WGNumobCommandGoalCompound` (in
`WGNumobClosingCompound`) hold these branches, so every root that uses them takes commands. A family root without them
ignores commands.

A root may read a stand down its own way. The crew's `WGCrewCompound` takes `WGNumobMoveNoFightCompound` and
`WGNumobCommandGoalCompound` but not `WGNumobStandDownCompound`, so a stood-down crewman keeps working. Every branch
that fights or readies for a fight (taking someone alive, falling back to patch up, the fight, the muster and the brace)
is gated with `MobCommandPrecondition` and `fight: true` but no `kinds`, which is met unless a command holds the fight.
Its fight branch also takes an attack command, which `WGCrewMayFightPrecondition` lets through whatever the crewman's
own rules say.

Who commands mobs now:

- Ship surrender (`WGShipSurrenderSystem`, NpcDialogue) stands down the ship's crew and every Numob mob aboard that
  is friendly to them. It issues the order as `surrender <grid>` and clears it when the ship takes its surrender
  back.
- A JudgeLine responder (`WGJudgeLineSystem`) sends each guard it posts after the threat nearest him, as
  `judgeline`, and clears the order when the guards stand down.
- `WGNpcIntentSystem` walks a numob NPC off after a hold-up or a theft with a move that doesn't fight, as
  `npc-intent`, for the phase's time, and clears it when the engagement resets. An NPC numob doesn't run, such as a
  cavern raider, still walks off through `WGCavernWalkerSystem`'s keys, and one whose brain runs the intent tree
  (`holds: true`) walks off through it.

Not commands:

- A crewman's post (`WGCrewComponent.Post`) is his standing assignment, not a command: it says which ship is his to
  hold, which decides whom he fights, and where his duty is worked. `WGCrewSystem.SetPost` is its one writer after
  spawning (encounter directors, JudgeLine, the ship roster), and applies it to the blackboard. A guard's patrol leg
  only moves where he walks (`SetPatrolPoint`), not his post. A command may send him elsewhere for a while; the post
  is where he goes back to.
- Remade (`WGRemadeDirectorSystem`) and the cavern people (`WGCavernWalkerSystem`, the raider, surveyor and trapped
  miner systems) don't run numob, so they can't take commands: their modes and walks stay their own jobs and keys.

## Building a root task

A root task is an `htnCompound`: branches in priority order, each with preconditions and tasks. A task is a subtree
(`!type:HTNCompoundTask`) or one operator. Subtrees, operators and preconditions are under `Content.Server/_WG/Numob/HTN`
and in `numob.yml`.

Each numob node says which components it needs, with `[NumobRequires(typeof(...))]`, or with `INumobRequirements`
when the answer depends on its fields (an inverted precondition often needs nothing). Operators derive from
`MobOperator`, which refuses to plan when the mob lacks one. `NumobTreeTest` fails a node that does neither.

Nodes for any mob:

- `MobChancePrecondition` - met with `chance` (0 to 1), rolled at each check.
- `MobCooldownPrecondition` - met unless the time stored under `key` is still ahead.
- `MobStartCooldownOperator` - stores a time `min` to `max` ahead under `key`, when the plan starts.
- The upstream `KeyBoolEqualsPrecondition`, `KeyFloatGreaterPrecondition` and `KeyFloatLessPrecondition` compare
  blackboard values. Don't use `KeyFloatEqualsPrecondition`: it compares the value with itself.

Errand nodes, under `HTN/PrimitiveTasks/Operators/Errands`, are for work that is not a fight: fetch a thing, carry
it somewhere, use it. Any NPC may use them, ship crews included. An errand is a compound whose branches are its
phases, each gated by what the mob holds (`MobHoldingPrecondition`), so a mob interrupted halfway picks up where the
world says it is, not where a script remembers it was:

- `MobFindEntityOperator` - the nearest entity matching `whitelist` (and not `blacklist`), `Loose` or `Anchored`,
  within `range`, stored under `key` with its coordinates under `coordinatesKey`. `nearKey` measures from another
  stored point. `claim` keeps other mobs off it while the plan runs, and `reject` leaves a thing that is still loose
  when a step of the plan fails alone for that long. A plan cut off by a better one, such as a fight or a command,
  rejects nothing (HTN marks a failed plan with `NPCBlackboard.WGPlanFailed` while it shuts down).
- `MobFindSeatOperator` - a free chair. `MobFindVendorOperator` - a powered vending machine selling a snack or a drink,
  and which item to buy. `MobFindItemOperator` with `sources: Held` and `checkUse: false` - what the mob holds that
  matches `whitelist`.
- `MobClaimOperator` - claims what an earlier step picked under `key` (such as a `UtilityOperator` pick) until the
  plan ends.
- `MobTakeItemOperator` with `unstow: false`, `setActive: false` and `rejectAll` (seconds every mob leaves a thing it
  couldn't take) picks a thing up, `MobUseOnOperator` (use the held thing on the target, such as rubbish on a bin),
  `MobVendOperator`, `MobSitOperator`, `MobConsumeOperator` (eat or drink the held thing).
- `MobWaitOperator` - stays put `min` to `max`, or for the seconds under `minKey` and `maxKey` (such as
  `MinimumIdleTime` and `MaximumIdleTime`). Use it instead of a random float and a `WaitOperator`.
- Put the upstream `MoveToOperator` between a find and an act, with `removeKeyOnFinish: false` when a later step
  reads the same coordinates.

A find fails to plan when nothing fits, so its branch is skipped, and that find does not look again for `retry`
seconds; each find in the tree is throttled on its own. Any `MobOperator` can hold itself back the same way with
`HoldRetry` (per mob and node; `MobPickBoltOperator` shares one key across every bolt), and tell a failed plan from
an interrupted one in `PlanShutdown` with `PlanFailed`.
Claims on things and on grid tiles, rejects (for every mob or for one), retry holds and item search holds are all
kept by `MobErrandSystem`; cover points claim their tile there, and the crew's chairs, puddles, outfits and medics'
patients use it too. A data field that names a blackboard key is drawn by
the editor as read or set from its name; mark it `[NumobKey(writes)]` where the name misleads.

**Jobs.** A job kept by its own system (a chef's dish, a medic's patient, a trader's flight, a Remade's order)
implements `IMobJob`: a name, its steps, the step a mob is at, and where that step is done. `MobJobSystem` finds every
system that implements it. One branch serves every step that is walked to: `MobJobPrecondition` (`job`, `stages`),
then `MobPickJobGoalOperator` (`job`, `targetKey`, and `rangeKey`, filled with the job's range or `defaultRangeKey`),
a `MoveToOperator`, then `MobJobStepOperator` (`job`, optional `interval`), which calls the job's `Act` for the step
the plan was made for. A step done without a walk gets its own branch. When the plan ends, the job's `GoalEnded` hears
whether it finished, failed or was interrupted by a better plan. `MobJobTest` fails a tree that names a job or step no
system has.

The operators that pick a point to move to or an angle to face are one class each, under
`HTN/PrimitiveTasks/Operators/Points`: `MobPickCoverOperator`, `MobPickFlankOperator`, `MobPickBoltOperator`,
`MobFaceGuardOperator` and the rest. Their scoring is in `MobTacticsSystem`. A pick that finds no way changes nothing;
the branch after it, `MobGiveUpOperator` (`what`: `Retreat`, `Return`, `Lurk` or `Shadow`), plans only while the mob
is still fleeing, heading home, lurking or shadowing, and gives that up as it starts.

## The behaviour editor

`python Tools/_WG/Numob/editor/serve.py` opens a local page that edits the root tasks, the subtrees and each family's
`root`, and every other Wolfgate module's HTN trees: any file under `Resources/Prototypes/_WG` that holds an
`htnCompound` is listed under its module's name (`NpcCrew/htn.yml`), with the compounds nothing else runs marked
`root`. Its schema covers every HTN operator and precondition, so crew nodes get cards and inspectors too:

- A compound draws as a tree read left to right: the selector, its branches top to bottom in the order they are tried,
  each with its guard conditions, then the branch's steps. A subtree step opens in place, so one view follows a
  behaviour down through every subtree; **Open all subtrees**, zoom and folding keep large roots readable.
- **Check against family** shrinks the branches that family can never run to one line naming the component it lacks;
  opened, they show the traits that give it. **Hide what … never runs** leaves them out.
- Cards word each node as a sentence ("if it is hurt past 35% of down", "Move to Target within MeleeRange"), from the
  templates in `Tools/_WG/Numob/editor/labels.js`, and name each branch after the subtree or last action it runs. A
  new node shows its type name until it gets a wording there; the problems list flags a wording that names a field the
  node no longer has.
- Cards list only the fields set away from their defaults. Blackboard keys show as coloured chips, filled where a node
  sets the key and outlined where it reads it; pointing at one lights up every use of the key in view, and its
  tooltip lists the compounds that set it.
- Clicking a card opens it in the inspector on the right, with typed inputs and the summary from the node's C# doc
  comment. Cards are dragged to reorder them, a condition onto a branch or step to make it guard that; Delete,
  Alt+↑/↓, Ctrl+D, Ctrl+Z and Ctrl+S work on the selected card. Editing a subtree warns when other compounds use it.
- A family's page sets its root, or makes a new one from the default root's branches it can run.
- The problems list shows unknown nodes and fields, missing required fields, subtrees that don't exist, family roots
  with branches the family can't run, and keys a node reads that nothing sets.
- **Save** rewrites only the prototypes that changed and keeps every other line, comments included. Comments inside a
  changed prototype are lost.
- **Upload YAML** downloads the changes for `loadprototype` on a running dev server. Every HTN mob replans at once, and
  the live mobs of a family whose root changed move onto it.

The page reads `Tools/_WG/Numob/numob_nodes.json`, built from the C# nodes by `NumobSchemaTest`. That test fails when
a node or field changes until the file is regenerated: set `WG_NUMOB_SCHEMA=write` and run
`Tools/_WG/Testing/test.ps1 -Test NumobSchemaTest`. `serve.py --check` re-emits every tree the editor opens and
reports any that would change.

## Rules for changing the root task

Only needed when a behaviour cannot be made from the existing components. Break one of these and mobs freeze or
twitch:

- Branch order in a root task is priority. A branch that must interrupt others sits directly in the root task, not
  nested in a subtree. Its preconditions stay in the root task too. The shared layer subtrees (the opening, the closing
  and their parts, and `WGCrewDutyCompound`) are the exception, kept for one copy of their branches. `HTNSystem` takes a new plan when any step of the old plan's
  branch record is higher than the new one's at the same depth, not only the first difference. So a nested plan
  whose precondition has turned false can be cut short by a lower branch with a smaller index below it.
- A precondition must not change anything. It runs many times a second for plans that are thrown away. Claim or
  reserve things in an operator's `Startup`. An operator's `Plan` only picks; it changes things in `Startup`.
  The one exception is a memo only the same node reads: `HoldRetry` after a search that found nothing, so the next
  replans don't search again.
- A new plan replaces a running one only when its branch is higher up, so a running plan finishes even after its
  precondition turns false.
- Idle is the last branch and has no precondition. The `MobDormant` branches sit at the top, then the `MobWary` ones.
- `MoveToOperator` with `shutdownState: PlanFinished` finishes at once, so it is never the last task of a plan.
- A `MoveTo` after a cover pick (`MobPickCoverOperator`, `MobPickFlankOperator` and the others) uses
  `rangeKey: MovementRangeClose`, or the mob stops short of its tile.
- Tunable numbers go on a component as data fields, never in code.

## Todo

- Camp life, patrol and wandering are incomplete, and idle life has ideas to explore.
  Now: `MobHaunt` only counts objects with `AlwaysHot` (bonfires and fireplaces), so most humanoids wander. Mobs
  don't sit, sleep or face each other. No mob uses `MobPatrol`, its points are random paths, and allies don't share
  the areas they have visited.
  Ideas: daily routines, objects mobs can use with a seat count and a cooldown, small idle movements between walks,
  sleeping mobs that wake on noise, and herds that turn together.
- Consider giving mobs healing items.
- Prototype humanoid mobs that fight in space with an EVA suit or hardsuit, a jetpack and an air tank.
- Consider family relationships, such as "Mercs are hostile to: (other mob types)", as a whitelist or a blacklist,
  or "Allied to: (mob types)" so they actively team up. There would probably be few of these, but it should at least
  be possible, even if none are set up.
  For numob this may replace faction relations. How factions treat each other is worth looking at.
- Explore a director system that manages a grid or area. It should only cover the places, mobs and groups where it
  makes sense: two groups of mobs on two different grids don't need to be balanced against each other.
- Explore smart objects that meet needs, such as a medkit cabinet or an ammo cabinet or armory. Mobs from a grid
  (their ship or base) know where these are and can go to them when they need to.
- Consider "Warn" and "Merciful" behaviours for intelligent mobs, each one switchable. Warn makes intelligent
  humanoids territorial. Merciful lets them spare players who stop attacking or run away, but they don't forgive a
  player who takes advantage of that mercy.
- Consider hive adaptation: hive bodies grow resistant to the damage type the hive takes most, until the player
  switches weapons.
- Finish grenades (research gap 9): mobs throw one they carry or find at a hidden hostile (`MobGrenadeSystem`), but
  no kit outside the crew's gives any, nobody moves away from a live grenade, and only the crew's hunt checks
  `BlastHeld`.
- Consider barks for animal mobs, such as screams or roars when they have the sounds. Maybe emotes for humanoids
  too, or at least a framework that lets devs add emotes and species sounds as barks.
- Consider changing barks in vacuum: the Speech module turns them into whispers that carry about 2 tiles, so a fight
  in a vented area is silent. Radios are not part of this yet.
- Animals on vgroids overheat in vacuum: their bodies reach 329-334 K against a 325 K limit, and they take Heat
  damage until they die. This comes from Wolfgate's temperature system, not numob.
- Research gaps marked todo: ambushes across a line, props, schedules, idle fidgets, waking from noise, flocking, a
  cap on live mobs, finding bodies, opening doors on patrol, covering exits and hit-rate rules.
- Syndicate mobs leave their loadout tool on the floor at spawn. The loadout hand pickup fails without numob too.
- Not tested yet: boarding a moving ship, cannon fire, and the overlay as a non-admin.
- Intelligent animal behaviour, such as Xenos: smarter than a normal animal.
- A trait that makes mobs loot you.
- Explore splitting the existing traits into smaller ones for more customisation, or combining ones that are always
  taken together.
- Interaction beyond combat, such as feeding animals so they don't attack you. Or others ones for humanoids. (Throw spesos at mercs?)
- Consider more complex movement and dodging in melee. Zombies may need their own, for example dumb melee against
  smart melee.

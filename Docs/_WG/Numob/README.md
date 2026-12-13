# Numob

Numob is Wolfgate's shared NPC AI. A mob's family decides how it behaves: Soldiers use cover and shoot in turns, a
pack surrounds its prey, zombies stand still until they see a hostile. None of that is written per mob.

It runs in game today. Every NPC ship crewman is a numob mob of the `Crew` family, and every killable trader one of
the `Traders` family (both `always: true`), so numob runs them whatever the cvars say. Simple mobs of a family with
`convert: true` are converted as they spawn. JudgeLine, NpcDialogue, NpcIntents and CavernEncounters command mobs;
NpcCrew, NpcIntents, Traders and Remade run their jobs through `IMobJob`; ship crews build their breaks and chores from
the errand nodes. The arena map holds a room for each family.

The name stays `Numob` for the module, its cvars and commands, and the shared parts keep the `Mob` prefix, since in
SS14 a mob is any living thing. Modules that build on it (NpcCrew) keep their own names and reach it through its
events, commands and jobs; numob never refers to them.

## Glossary

- **Numob** - this system. Its main system, component, cvars, commands and files are named `Numob` or `numob`.
  The other parts keep the shorter `Mob` prefix (`MobSenses`, `mobFamily`, `mob_traits.yml`).
- **Simple mob** - a mob whose original root task is in a `mobConvertRoots` list, such as `SimpleHostileCompound`.
- **Root task** - the HTN task a mob runs (`rootTask` on its `HTN` component). Numob's default root task is
  `WGNumobCompound`; a family can name its own with `root`.
- **Original root task** - the root task on the mob's prototype. A mob numob doesn't take keeps it; a mob that loses
  its `Numob` component goes back to it.
- **Branch** - one entry of a root task: preconditions, then the tasks to run when they all pass.
- **Subtree** - a named `htnCompound` in `numob.yml` that a root task's branch runs, such as `WGNumobFleeCompound`.
  The roots share them.
- **Requirement** - a component an HTN node needs. A branch with a node whose requirement the mob lacks never runs.
- **Family** - a `mobFamily` prototype. It says which mobs it matches and which traits they get. Zombifying, or any
  change to a spawned mob's factions (`NpcFactionSystem.RefreshFactions` raises `NpcFactionsChangedEvent`), picks the
  family again, swapping the mob's traits and root task. A faction change is judged at the next update, once the
  factions are set; a mob numob runs keeps its family when the new factions only reach the catch-all one.
- **Trait** - a `mobTrait` prototype: a list of components with values.
- **Layer** - the slot a trait fills: Body, Doctrine, Ability or Tuning.
- **Convert** - numob adds `Numob` to a simple mob of a `convert: true` family as it spawns, which swaps its root task
  to its numob root task. A mob numob runs keeps running it after that, whatever the cvars are switched to.
- **Hostile** - an entity the mob knows about and its faction is hostile to.
- **Known hostiles** - everything the mob knows of hostiles: one list on its senses (`MobSensesComponent.Known`),
  filled by its own sight, hearing and hits, its allies' alerts, its squad's memory and radio reports. A module
  outside numob tells a mob of a hostile only through `MobSensesSystem.Report`.
- **Target** - the one hostile the mob has picked to fight. The senses keep the hostile they judge best under the
  blackboard key `WGHostile` (`NumobBlackboard.Hostile`) and move `Target` only while the mob runs a fight, so a chore
  that keeps its own thing in `Target` is never turned onto a hostile.
- **Held hostile** - one the mob knows and tracks but never picks as its target: a module's rule only lets it cover
  the hostile (`MobOverwatch`), enough of its squad already go after it unseen (`MobSquad.hunters`), or a wary mob
  only fears it.
- **Threat** - whoever last hurt the mob, kept by its senses (`MobSensesComponent.Threat`). For a mob with `MobWary`,
  also what it is watching or running from, or only the spot it came from.
- **Ally** - a living mob of the same or a friendly faction.
- **Group** - the side a mob fights for on the grid it serves (`MobGroupKey`): its leash home grid and its lowest
  faction ID, unless its family names another, as crew name their crew and their post's grid. `MobGroupSystem` is
  the one registry: squads, hives, packs, herds, lurkers, leaders, grenade cooldowns and comms nets all group by it,
  and it re-derives each mob's key every second, so a mob whose faction, post or crew changes moves to its new group.
  Who counts as a mob's own is always asked of the group; being an ally only decides whom it spares and alerts.
- **Squad** - the mobs of one group that stand within `squadRange` of its first member. Each member has a role in a
  fight: Line, Flank, Suppress, Rest, or in a retreat FallBack and Cover.
- **Squad confidence** - one value from 0 to 1 per squad: members alive, their health, guns against the hostiles'
  guns, a leader alive and members fleeing.
- **Awareness** - how far a mob is from noticing a hostile it can see or hear, from 0 to 1. At 1 the hostile is known.
- **Difficulty** - aim, awareness, tactics and toughness scales set on the mob, grid or map. The server
  difficulty applies by default. A scale of 1 is normal.
- **Alert level** - one value per mob (`MobSensesComponent.AlertLevel`: Calm, Uneasy, Searching, Alerted, Engaged),
  worked out in one place each sense pass from the states below; `MobAlertLevelPrecondition` reads it.
- **Alert** - a position the mob has not seen a hostile at itself. Contact: an ally sees a hostile there. Loud: a
  gunshot or a hit came from there. Quiet: the target was lost there.
- **Asleep** - paused because no player is in range (`npc.pause_when_no_players_in_range`). Every NPC does this.
  The sleep pass is numob's (`NPCSystem.Sleep.cs`); a module keeps an NPC thinking by answering `NPCStayAwakeEvent`,
  as the crew do while they have work.
- **Dormant** - standing still until it sees a hostile, because the mob has `MobDormant`.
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
- `Resources/Prototypes/_WG/Numob/mob_traits.yml` - the traits a family lists. A module's own traits stay in its
  folder: `Resources/Prototypes/_WG/Traders/numob.yml` (the Traders family) and
  `Resources/Prototypes/_WG/NpcCrew/skills.yml` (crew skill).
- `Resources/Prototypes/_WG/Numob/numob.yml` - the default root task `WGNumobCompound` and the subtrees the roots
  share. Content developers do not edit it.
- `Resources/Prototypes/_WG/Numob/family_roots.yml` - root tasks for families that run only some of the branches.
- `Tools/_WG/Numob/editor/` - the behaviour editor, and `Tools/_WG/Numob/numob_nodes.json` the node schema it reads.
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
   A module can add traits that depend on the one mob, such as a crewman's skill, by answering
   `MobCollectTraitsEvent`; they merge after the family's and before those named on the mob's `Numob`. A module whose
   answer changes calls `NumobSystem.ReapplyTraits`: a change that keeps the same components (a tuning swapped for
   another) puts the new values on in place, keeping what the mob knows; any other takes the old traits off first.
4. Values are merged one by one. A trait only lists what it changes, and a trait with a `parent` (the `RealWeapons`
   variants) starts from its parent's components and layer. A value written on the mob's own prototype wins over
   every trait. Difficulty then scales the result once, each time the traits go on.
5. The mob's root task is swapped to its family's `root`, or to `WGNumobCompound` when the family names none. Each
   branch needs components, so a mob only does what its traits gave it.
6. A trait can add behaviour without a root of its own: its `slots` put subtrees into the empty slot compounds the
   shared layers run (`WGNumobSlotReflex`, `WGNumobSlotCombat`, `WGNumobSlotDuty`, `WGNumobSlotIdle`;
   `MobTraitSlotSystem`). A branch needs an active contributing trait. Multiple owners share one branch.
   Slot order follows trait layer, then ID. Cycles, unknown slots and missing subtrees are rejected.

A dead mob keeps its traits: death drops what it knew and its fight (`MobStandDownEvent`), and a revived mob carries on
with its squad, morale and kit. Its traits come off only when its family changes.

Code never checks which family a mob is in. If two families must differ, they differ in a value, or in the
relation lists below.

Which hostiles a mob fights is decided each sense pass. Numob gathers the faction hostiles in sight, adds members of
families its family is `hostileTo`, lets the mob's own modules add more (`MobSenseHostilesEvent`), then judges each
once: a family it is `alliedWith` is dropped, one it `spares` is dropped until it hurts the mob, and for a mob with
`MobRules` every system answering the broadcast `MobJudgeHostileEvent` gives a verdict, Engage, Hold (known and
watched but never its target) or Ignore, of which the strictest wins. Any module can add a rule this way without
owning an event on the mob; a commanded attack target is never judged. `MobRules` comes from a module, not a trait:
NpcCrew puts it on every crewman and NpcIntents on every intent NPC. The crew are the example: their rules
(`WGCrewWeaponSystem.Assess`) answer it in NpcCrew, a boarding party's hold-fire in NpcIntents, and the Boss, whom
crew never go after, in ShipCommand.

A module tells a mob of a hostile through `MobSensesSystem.Report(mob, hostile, at, seenAt, keepUntil, held,
alert)`, never by writing to its memory. The hostile is known where the caller places it (where it stands when no
place is given, and one already known then stays where it was), kept at least until `keepUntil`, and `alert` adds a
contact alert there. The next sense pass judges it like any other. NpcCrew's rally on a ship's tamperer and a
holding squad rally use it. A mob tracks a hidden hostile's real position only within its `intuition` of sensing it
itself, so a reported place stays where it was reported.

Run `numob <uid>` in the console to see what a live mob got: Family, traits, root task, whether it is asleep, its
running plan path and job, its state lines and a count of its recent decisions. `numob <uid> why` also explains its
branch choices and records how its next plans are chosen and end, until `numob <uid> why off`.

## Families that exist

Each family in `mob_families.yml` has a short `desc`.

| Family | Body | Doctrine | Kit | Converted |
|---|---|---|---|---|
| Crew | CrewBody | Soldier, without SoldierMorale | crew's own | no, NpcCrew adds `Numob` |
| Traders | WGTraderBody | WGTraderWary | no | yes, whatever the cvars |
| CavernRaiders | Humanoid | Raider + WGCavernRaiderMorale | no | yes, whatever the cvars |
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
| DinosaurBosses | Animal | Suicidal | no | yes |
| FaunaPacks | Animal | Pack | no | yes |
| Wildlife | Animal | Pack | no | yes |
| CavernHorrors | Animal | Predator | no | yes |
| Flesh | Animal | Predator | no | yes |
| FaunaPredators | Animal | Predator | no | yes |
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
- **Traders** - every HTN mob with a `Trader` component on `WGTraderCompound` (the killable traders). Priority 150
  puts it over the families that match a human by faction or parent; NPC crew who trade stay Crew. A trader never
  fights: he is wary of monsters, `TraderFleeSystem.Spook` startles him at whoever hurts or frightens him
  (`MobWarySystem.Startle`), morale's flee state runs him off, and he walks back to his stall.
- **CavernRaiders** - the tunnel raiders (`WGCavernRaider`), on `WGCavernRaiderCompound`: the intent tree for a
  hold-up, then numob's fight. `WGCavernRaiderMorale` runs one off about half hurt when alone; allies hold him longer.
  `RealWeapons` lets him reload and pick up guns. `WGCavernRaiderSystem` only makes his drop.
- **Stalkers** - the `Xeno` faction mobs that are not hive xenos, such as spiders.
- **Bosses, Companions, Neutrals** - not converted. They keep their original root task.
- **MercenaryMedics, SyndicateMedics** - the mercenary paramedic and the Syndicate naval medics. They take their
  soldiers' traits and `Medic`.
- **MercenaryBosses, ExplorerBosses** - the mercenary captain and the explorer boss. They take their soldiers'
  traits and `Leader`.
- **Bosses, DinosaurBosses** - carry the `Leader` trait.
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

**A family that only does some things.** Give it a `root` in `family_roots.yml` that lists only the branches it uses,
copied from `WGNumobCompound` in the same order. Every root follows the layer order written at the top of
`numob.yml`: reflex (hazards, commands that forbid the fight), survival (dormant, wary, morale), combat, duty, idle.
Each layer is a shared compound, so a root is built from them rather than copies:

- `WGNumobOpeningCompound` runs `WGNumobHazardCompound` (rolling out a fire, walking out of a hazard),
  `WGNumobStandDownCompound` and `WGNumobMoveNoFightCompound` (a move or retreat with `fight: false`).
- `WGNumobWorkOpeningCompound` is the opening without the stand down, for a root that works on through one.
- `WGNumobDutyCompound` runs `WGNumobCommandGoalCompound` (a command's move, or its hold once there), a squad's rally
  and overwatch.
- `WGNumobHolsterCompound` puts a drawn weapon away; `WGNumobJobCompound` works the mob's job under way.
- `WGNumobClosingCompound` runs the duty, the holster, the job and `WGNumobQuietCompound` (investigate, search,
  return, guard, glance, idle).

`WGNumobLivestockCompound` is the example: it starts with the opening and ends with the closing. A root that must
read one of these its own way takes the parts it wants, as the crew's does. A closing branch the family can't run
just never plans. Each branch keeps its preconditions and runs a subtree. At startup `NumobRequirementsSystem` logs an
error for each branch the family's traits can't run, naming the node and the missing component.

**A family with no other brain.** `always: true` puts its members on numob whatever `wg.npc.numob` and
`wg.npc.numob_convert` say, and converts them if the family has `convert: true`. The Crew family has it, since crew
fight only through numob's combat, and so does Traders, since only numob runs a trader off.

**Families that feud or team up.** List other families on a family: `hostileTo` fights their members on sight and
never counts them as allies, whatever the factions say; `alliedWith` counts them as allies and never fights them;
`spares` leaves them be until one hurts the mob, without making them allies. Each list is one-way, so list both sides
for a feud or an alliance. They only name families of mobs numob runs; a player has no family, so factions still
decide about players. An unknown family, or one listed twice, is logged at startup. No family sets these yet.

```yaml
- type: mobFamily
  id: Mercs
  # ...
  hostileTo:
  - Pirates
  spares:
  - Traders
```

**One mob that differs from its family.** Put `Numob` on its prototype with `traits:` (added on top of the family's)
or `family:` (forces a family). Or write the component value on the prototype, which wins over traits.

Check the result in game with `numob <uid>`. Before writing a family, read a live mob's faction and root task:
Faction `Xeno` also holds spiders and Fervidus life, which is why the Xenos family matches by parent only.

## Trying the examples

Spawn the entity ID in the admin entity menu on a pressurized floor with gravity. Inspect it with
`numob <uid> why` to record subsequent branch choices. A watch stores the failed conditions during planning,
including chance rolls. Reading a trace never evaluates the conditions again.

| Entity | Setup and expected result |
|---|---|
| `WGTimidGoat` | Leave it alone, approach within seven tiles, then withdraw. The `Animal` and `Prey` traits on the default root handle the flight and return to idle. |
| `WGPatternDragon` | Place a hostile in sight six tiles away. The dragon telegraphs its first action for two seconds and recovers for two seconds. At half health the next choice uses the second phase. |
| `WGPatternKing` | The King signals a smoke cloud with sparks and a cry. It pursues during recovery, speeds up after 30 seconds, and calls its court at 66% and 33% health. |
| `WGRouteCleaner` | Leave four tiles free to the east and three north. Spill a little blood near the second stop. Cleaning takes priority and the bot returns to that stop. Pure water can evaporate and the stock query skips it. |

The examples live in [patterns.yml](../../../Resources/Prototypes/_WG/Numob/patterns.yml).
Give a scripted combatant `WGScriptedAbilities` and `MobPattern`. List each weighted action in `FaunaAbilities`.
A step can also spawn an `effect` at the creature, with an optional `sound` and `telegraph` entity at the start of
its `windup`. The action is chosen once. Losing the target or interrupting the step cancels the pending cast.
The pattern owns action selection. Fauna still owns range, visibility, cooldowns, action events and telegraphs.
Fauna keeps the mob busy for the longer of its configured `hold` and the active charge, slam, line or burst
telegraph. The step adds `recovery` after that window.

A phase runs its `steps` in order. Each step chooses among usable entries in `actions` by positive integer weight.
A step with only `recovery` pauses. When no action can run, the ordinary tree can move or fight until one can.
The cursor advances on a successful action, survives a replan and starts at step zero for a different opponent.
Set `loop: false` to finish once per target. Phase zero is the default. The last matching later phase wins.
Healing never resets a phase. Combine `healthAtMost`, `after` (seconds from first activation), `inHazard` and
`signal` to require all specified conditions. An encounter owner can raise `MobPatternSignalEvent` on the mob.
Recovery finishes before the transition commits. A phase can multiply movement by `speed` and set
`moveDuringRecovery: true` to let ordinary pursuit and melee run between casts. After `resetAfter` seconds
without a visible hostile (default 20), the pattern clears its target, timer, phase and signal. Fauna keeps
the creature's health, spent summons and action cooldowns. The Remade Director keeps its encounter policy.

## Components

Every field is a YAML value with a default in the component's file under `Content.Server/_WG/Numob/`. The fields
named here are the ones worth tuning. Times are seconds, distances are tiles.

**Numob** - marks the mob.

- `traits` - adds traits on top of the family's.
- `family` - forces a family.

**MobSenses** - what the mob knows. It keeps a scored list of hostiles and picks one target. A body that is downed
or out cold is not a target. A system that changes what the mob should do calls `MobSensesSystem.Rethink`, which
replans it within half a second, no more than 8 mobs a tick. `Reveal(target, until)` makes a stealthed body visible to
every mob for a while (a scan, a flare); `IsStealthed` honours it. Sight is worked out once per pass for the 6 nearest
candidates and cached for 100 ms, and `SeenThisPass` reads it.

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
  an alert. Every awake numob mob looks from `MobSensesSystem`'s update; preconditions and operators only read what
  the last look left (`Sense` changes nothing). A change it should act on, such as a new target or a hit, makes it
  look and plan again at once.
- `visibilityHold` (0.4) - whether its target is in sight must stay changed this long before the mob plans again
  for it, so a target flickering in a doorway doesn't replan it every look. A new target, or one seen for the first
  time, replans at once.
- `hostileMemory` (15) - how long a hostile is remembered.
- `intuition` (3) - how long it still knows where a hidden hostile really is, counted from when it last sensed it
  itself, by sight or a blow (`MobKnownHostile.SensedAt`). One it was only told of stays where it was told.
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
- `lowAmmoGun` (0.75), `lastAmmoGun` (0.4) - how much of a gun a member low on ammo, or on its last rounds, counts
  as in squad confidence. A squad short of ammo retreats sooner.
- `SoldierMorale` and `Raider` require two members (`electMinSize`) and wait 20 seconds (`succession`)
  to replace a lost leader. Their `leaderTrait` supplies the `ElectedLeader` morale settings. A natural leader
  takes precedence immediately. Ship crews retain their own election and rally settings.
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
- `electLeader` (Soldier and Raider), `leaderSteady` (0.15), `leaderDeathPenalty` (0.5) - a squad with no member that
  leads by a `MobLeader` of its own elects its healthiest member, the longest in the squad on a tie, and keeps it
  until it falls or leaves. The elected member gets a `MobLeader` with these numbers, so it steadies the squad, its
  death shakes those who see it (and they bark `leader-down`), its surrender makes the squad surrender and the squad
  gains `leaderBonus`. One member that elects is enough.
- `retreatMode` (Waves; Rally on CrewBody) - Waves is the retreat above. Rally (`MobSquadSystem.Rally.cs`) is
  called when `rallyLosses` (2) members went down within `rallyLossMemory` (120), or confidence drops below
  `retreatBelow` in contact, with `rallyMembers` (3) on their feet and a living member that `rallies` to lead it (the
  squad's leader first). The followers gather at a rally point, hold it with weapons up and every unseen hostile held
  and remembered, and push together after `rallyHoldQuiet` (10) without sight of a hostile, or after
  `rallyHoldLimit` (45) for stragglers. A push lasts at least `rallyPushTime` (30) and until `rallyPushLull` (10)
  out of contact, then a fresh rally point is picked. The rally ends below `rallyHoldMembers` (2), with no member
  left to lead it, `rallyAbsentGrace` (20) after the last known hostile, or `rallyGiveUp` (90) without sight of one.
  One member in Rally mode is enough, and the leader's numbers rule. A module picks the point and its places
  (`MobSquadRallyPointEvent`; unhandled, the follower nearest the squad's middle), keeps members out
  (`MobSquadRallyJoinEvent`) and hears each posture (`MobSquadRallyEvent`). `WGNumobRallyCompound` walks each
  follower to its place, weapon drawn, and has it cover the way in. The crew's muster is this mode, its point from
  `WGCrewMusterSystem`.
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
  cached per mob for 0.25 seconds (`MobHazardSystem`), so the wider second pass, the path checks and steering ask
  again for free; a new hazard is noticed that much later at most. Sight-line answers are cached for the tick and
  shared by every mob searching against the same threat. All searches together cast at most 600 rays a tick
  (`MobTacticsSystem.RaysPerTick`): a search that runs out waits for the next tick and goes on where it stopped.
- `MobTacticsSystem.PickFallBackPoint` runs the same cover search against one named hostile, for a mob that falls
  back by its own rules: no cooldown, and a miss leaves no trace on the mob.
- `duckOnSight` defaults to true. Crew set it to false so they can answer a boarder on first contact.
  Suppression can still send them into cover immediately.
- `duckMin`, `duckMax` set the duration of a duck. `duckChance` controls how often a mob ducks between bursts.
- `chargeDistance` (6) - a mob with no gun charges an armed target closer than this and only takes cover from one
  farther away. After a search finds no cover it does not look again for `noCoverHold` (5 seconds).
  That hold, and the cover-search cooldowns a planning pass records, are memos of a failed search, so the planner
  doesn't repeat a search it just lost; they change no decision on their own. What a failed search makes the mob
  do, the no-cover bark and the wait after finding no fire or clear point, happens only if the plan that planning
  pass made is the one the mob starts.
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
- Morale can sink below zero, so a `regroupBelow` or `fleeBelow` of 0 or less turns that state off, as the Soldier
  doctrine without SoldierMorale (the crew) has them. A rout, a hive pulling a body back or a wary mob's flight still
  makes it flee: morale owns fleeing.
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
  death: it never flees, regroups or surrenders again and re-arms from its bag. 0 turns it off, as Prey and Herd do.

A fleeing mob shows a yellow `!` beside its head, and a surrendered one a white figure with its hands up to the
right of its head (`MobMoraleSignal`, the only part of numob the client sees with the overlay off).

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

**MobEva** - in bad air the mob goes on internals from a charged suit tank, swapping a run-down one for a spare in
reach, or from any breathable tank it carries; back in good air it comes off them after `keepOn` (5). It checks every
`interval` (0.5), asleep or not. `reservePressure` (300 kPa) is a run-down tank; `foulAir` (1) and `cleanAir` (0.5)
kPa of other gases put internals on and take them off. A module dresses the mob or sends it to air first through
`MobEvaCheckEvent`, as the crew's void kits and canister refills do. `MobEvaSystem.IsImmune` says whether a mob
needs no air at all. On CrewBody. Walking out of bad air stays `MobHazard`'s.

**MobOverwatch** - covers a held hostile: weapon drawn, standing where it is, facing the way the hostile would come
(`MobOverwatchOperator`), until it may fight it, numob no longer holds it, or it has covered it unseen for `limit`
(90). `enabled` turns it on or off (the crew's skill traits, from Regular). `MobOverwatchAttemptEvent` lets a module
forbid it, as the crew do for the helm, the guns and a crewman not provoked. On CrewBody.
It is not `MobSensesSystem.Brace`, which only sharpens a mob's senses after a report.

**MobRules** - no fields. A module puts it on a mob whose candidate hostiles it judges through
`MobJudgeHostileEvent` (see How a mob gets its behaviour).

**MobItemUse** - picks up and uses healing items, and grenades found within `searchRange`.

- `treats`, `treatGap` - whether and how often it treats its own wounds in a fight.
- `treatsCalm`, `calmTreatGap` (8) - outside combat, `WGNumobCalmTreatCompound` checks carried medicine first,
  then looks for a useful loose item in sight within `searchRange` (6 tiles by default). Crew use the supplies
  listed in `conjureTreatment` as a fallback. Self-treatment selects a compatible wound independently of combat aim.

**Grenades** (`MobGrenadeSystem`, task `MobGrenadeOperator`) - a mob throws a grenade it carries, or one it picked up,
at a hostile it lost sight of `minUnseen` seconds ago, to the tile nearest where it last saw it that has a clear line
to it, so the blast reaches round the corner. It shouts its `grenade` bark (or a plain line) first, keeps the
landing outside its own blast and clear of anyone it spares, leaves `minFuse` on the fuse when it lands, checks again
before letting go, and keeps its side from hunting into the blast (`BlastHeld`). One throw per group per grid every
`groupCooldown` seconds; the group is the mob's `MobGroupKey`. Families change who throws, at whom and whom it spares through
`MobGrenadeAttemptEvent`, `MobGrenadeTargetsEvent` and `MobGrenadeSpareEvent`, as the crew do.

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
- `earlyReload` (0; 0.34 on `RealWeapons` and its variants but Explorer and Cult) - reloads before empty when no ally
  is reloading.
- `reloadAnyway` (2.5) - a mob with no cover to reload in reloads in the open after this long.
- `drawSlots` (CrewBody: back, suit storage, belt, pockets) - equipment slots it draws its
  weapon from at a fight (`MobDrawWeaponOperator`) and holsters it back into after (`MobHolsterWeaponOperator`), a
  gun in the first slot over any other. A weapon it picked up is drawn where it is held and holstered in the first
  free slot that takes it. A dry drawn gun goes back to its slot and the next best weapon comes out (numob's stow).
  `MobWeaponDrawnEvent` tells modules of a draw; the crew call it aloud.
- `prefersGuns` - an unarmed mob looks for a gun before a melee weapon, even one that never had a gun.
- `bottomless` - never runs dry: an empty gun with no ammo found is filled back up where it stands after the usual
  reload time. The crew set it from `InfiniteAmmo` as the traits go on.

`MobInventorySystem` is split by job: `.Kit` arms the mob on spawn, `.Guns` answers gun state, `.Reload` finds ammo
and reloads, `.Hands` stows and wields, `.Draw` draws from and holsters to the draw slots. The gun and hand primitives need no `MobInventory` on the mob, and the crew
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
- With a gun that is empty or at `refillAt` and no loaded spare it walks to an ammo box whose rounds fit, carried
  or in sight, takes the box in hand and uses it on the magazine in the gun, or on the gun itself when it takes
  loose rounds (revolver, shotgun, bolt rifle). The box then moves its rounds over one at a time. When the refill
  ends the box goes into a bag or a spare slot.
- Low on ammo and with no hostile, alert or threat, it fetches ammo for its gun from the floor within `searchRange`
  or from a supply point, and puts it in a bag or a spare slot. With no magazine or loose round to fetch it takes
  an ammo box whose rounds fit. A mob that put its dry gun away fetches ammo for that gun the same way.
- With none to fetch it fills up from an ammo box that fits: the gun or its magazine first, then the magazines it
  carries, emptiest first. A dry gun it put in a bag is taken out again for this.
- The ammo state shows on the overlay's gun line and is what `MobAim`, `MobSquad` and `MobSquad` read. The
  `LowAmmo` bark fires when the state gets worse.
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

**MobComms** - reports a hostile to allies out of earshot, from the Radio trait (Crew, Syndicate, Mercenaries,
Pirates, Marines, Explorers) or the HiveCall trait (Constructs). A report sends only the nearest few
allies and braces the rest, so one mob can't pull a whole base. A listener's module can refuse a report
(`MobCommsDeliverEvent`), and the caller's hears that one went out and how many it reached (`MobCommsSentEvent`):
the crew pass reports only between working crew headsets on the intercom and have the caller say his line.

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

**MobBark** - barks on 33 events. `sets` lists the bark sets it speaks from, the first with lines for an event wins.
The Humanoid body sets the events but names no set. The Animal body has no set and barks with emote sounds only.

**MobWary** - one component behind Prey, Herd and Territorial. It only steps its reaction: calm, uneasy, hold,
flee or fight. Its senses notice and track what it fears as held hostiles, keep its threat, and pass its notice to
allies (`MobSensesSystem.WarnAllies`): wary allies grow uneasy or react with it, others get a contact alert when it
reacts. Its flight is morale's flee state, so Prey and Herd carry a `MobMorale` that flees for nothing else; a wary mob
with no way out (`MobGiveUpOperator` `Retreat` in `WGNumobFleeCompound`) fights a close threat in melee or holds. A
wary mob holds every known entity its faction is not hostile to, so it fights only what it claimed.

- `reaction` - Flee or Fight.
- `fears` - the factions it reacts to, though its faction is not hostile to them.
- `warningTime` gives territorial fighters a grace period before attacking. A hit provokes them immediately.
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

**MobPack** - pack members of one group take places on a ring around the target and rush together.

- `shadowRange`, `spread` - the ring's distance in tiles, and the degrees between members.
- `minAllies`, `shadowTime` - they rush once this many allies are in place, or after this long.
- `tell` (0, HiveStrike 0.6 s) - once all are in place they hold for this long, then rush together.

**MobHerd** - wander and flight favour staying near herd members of its group. `range` (20), `cohesion` (3).

- `alignment` (1) - how strongly a wandering member walks the way its herd is moving.
- `followShare` (0.4) - when this share of the herd is moving, a standing member stops waiting and sets off too.

**MobLurk** - a member with few allies beside it hides out of the target's sight and waits.

- `maxAllies` - the most allies it may have beside it.
- `range`, `notice` - it hides between these distances from the target and attacks within `range`.
- `patience` - it also attacks after this long, when hurt, or when members of its group arrive.

**MobLeader** - raises the morale of its group. The Leader trait gives it for good; a squad with `electLeader` gives
it to the member it elects.

- `range`, `steady` - members of its group within range get `steady` added to morale.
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

**MobRoutine** schedules activities for idle humanoids. Their cycle includes six minutes at idle spots,
four on patrol, another six at idle spots and four resting. Each mob starts at a random point in the cycle.
A mob without a free bed falls back to its idle spots.

**MobPatrol** with `roam: true` picks areas of its grid that have gone longest without a visit. Patrols share
visit times. A configured route or a module's patrol points take precedence.

**MobPatrol** accepts a `route` of local tile offsets from the spawn point. The origin follows its grid.
Use `Ordered` to stop at the end, `Loop` to wrap, `Random` to pick another stop or `PingPong` to reverse at each end.
A stop has an `offset` and a `wait` in seconds. A failed movement skips the stop after a short backoff.
A higher-priority service call keeps the index and the original departure time. With no configured route, the
guard's round reserves a tile and advances the route only at execution. It uses `MobPatrolPointsEvent` and `MobPatrolPickedEvent`.

A single mob can take more traits than its family's, listed under `traits` on its `Numob`.

## Home areas

Humanoids with `area: true` on `MobLeash` share a home area. Nearby homes of the same faction form a group
on the grid. The bounding box grows by `margin` tiles on each side. Mobs may travel another `stray` tiles
beyond that boundary. The Humanoid defaults are 12 and 8 tiles respectively.

Place `WGNumobAreaMarker` to define a fixed area for the mobs that spawn within it. Its `MobAreaMarker`
component sets the size. Animals, undead and constructs keep their distance-based leash.

## Cvars and commands

- `wg.npc.numob` (default true, server only) - read as each mob spawns. Off, a mob that spawns is neither converted
  nor run by numob, even with `Numob` on its prototype, and keeps its original root task; the members of a family
  with `always: true` (crew, traders) still are. Switching it changes only later spawns: mobs already on numob stay on
  it, and mobs that spawned with it off stay off. A mob numob runs that dies and rises, or changes faction, stays on
  it.
- `wg.npc.numob_difficulty` (default 1, server only) - the difficulty of mobs with no `MobDifficulty` on them,
  their grid or their map.
- `wg.npc.numob_convert` (default true, server only) - the kill switch for conversion. On, mobs of a family with
  `convert: true` are converted as they spawn; off, only `always: true` families and the arena map convert. Only
  simple mobs are converted: the root task must be in a `mobConvertRoots` list or the family's `roots`, and a
  prototype in the family's `exclude` keeps its own. Mobs on `Fauna*`, `WGRemade*` or crew root tasks keep theirs. A
  mob with `WGCrew` matches the `Crew` family, which never converts: crew get `Numob` from NpcCrew whatever this cvar
  says. Like `wg.npc.numob`, it is read as each mob spawns.
- `wg.npc.numob_overlay` (default false, client only, needs the Debug admin flag) - on, every mob with `Numob` within
  20 tiles of you gets a box above its head. Line 1 is its family and traits. Line 2 is its state: Asleep, Wary,
  Morale with its value and suppression, and Dormant, Awake or Returning home, each only when the mob has it. Then
  one line each, when it applies: what it is doing (the branch and the running task), its target with distance and
  seen or hidden, its alert, its awareness, its gun with rounds and `dry` or `blocked by ally`, ducking or no cover
  found, its squad with role and confidence, its attack slot and its order. The last lines are its 5 newest
  decisions with score and age in seconds.
- `numob <uid> [why|why off]` - what a mob got, what it runs and what it decided lately; `why` traces its plans.
- `numobdemo [seed] [vessel] [event] [family]` - builds a vgroid on a new map with convert on, puts a ship beside it
  and moves you onto the ship. Takes about 3 minutes. Arguments go in any order. The defaults are a random seed,
  Guppy, `BluespaceDungeonBasalt` and the vgroid's own mobs. A family swaps every vgroid mob for a random arena spawner
  mob of that family, on the same spot.
- `numobcrew board|fight|clear` - sets up a ship crew test. `board` spawns a crewed ship to board and a kitted ship
  for you, `fight` two crewed ships with orders to attack each other, `clear` removes them. Arguments name the
  vessels, crew profiles and a boarding rule (`warn`, `ignore` or `hostile`).
- `numob stats` displays the counters for the current interval and starts a new interval.
- `numob barks` lists spoken lines and the reasons other lines were skipped.

Each mob keeps its last 16 decisions. Read them in View Variables on the `Numob` component under `Log`. A
`FriendlyHit` decision on the shooter, and a line in the server log, mark every hit on an ally. Numob's own
decisions are the `MobDecisionKind` names; another module logs its own under a name of its choosing with the string
overload of `NumobSystem.Log`, without adding to the enum.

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

- The start room, the mercenary scenes Squad and Choke, the zombies and the viscerators.
- Hall, Dead end, Items (guns, ammo, melee, grenades and healing on the floor), an open field and the dinosaurs.
- Eleven humanoid bases of 30 by 25 tiles: Mercenaries, Punks, Cultists, Explorers, Syndicate, Pirates, Marines,
  Wizards, VoidShades, Squatters and the experimentation victims. Each has beds, seats, a fire, lockers and crates
  with guns, ammo and healing items, airlocks on its own power, and items on the floor.
- The livestock, then the alien, construct and animal rooms.

## Ships

- Ship crews (`WGCrew`) are numob mobs of the `Crew` family (traits `CrewBody` and `Soldier`), added by
  `WGCrewNumobSystem` in NpcCrew. Numob alone decides for them: crew code configures it through trait values, events
  and jobs, and never picks targets, adds or strips combat components or branches inside steering (the guard test
  `WGCrewTest.CrewCodeLeavesCombatAndSteeringToNumob` checks this). Their root stays `WGCrewCompound`, which takes
  numob's layers (`WGNumobWorkOpeningCompound`, `WGNumobDutyCompound`, `WGNumobHolsterCompound`) and fights only
  through `WGNumobCombatCompound`, gated by `MobMayFightPrecondition`.
  - Perception and targets are numob's: what a crewman knows is his senses' `Known`, filled by his own sight, his
    squad's memory and numob's radio (the Crew family's `Radio` trait, which `WGCrewCommsSystem` gates on a working
    crew headset). Crew code that names a hostile, such as a rally on a ship's tamperer, tells numob through
    `MobSensesSystem.Report`. The crew add only their marked hostiles and an attack command's target through
    `MobSenseHostilesEvent`; their rules (`WGCrewWeaponSystem.Assess`, answering `MobJudgeHostileEvent`) drop the ones
    a crewman leaves be and hold the ones he may only cover (`MobKnownHostile.Held`): numob tracks a held hostile but
    never makes it the mob's target. Out of sight a crewman follows only a hostile numob's memory holds. How many go
    after an unseen hostile is the squad's `Hunters`, set from the crewman's skill; the rest hold it, and numob's
    overwatch (`MobOverwatch`) has them cover its way in for up to 90 s.
  - A crewman's attackers are one record: a timed grudge in `MobAggroSystem` (`Grudge`, `HasGrudge`, under
    `numob-grudge`), read through `WGCrewSystem.HasGrudge` and `StruckBy`. The crew answer `MobRetaliateEvent`, so
    upstream retaliation keeps no memory of its own for them, and numob's senses (`Threat`, a known hostile's
    `Damage`) are what his rules read for who struck him. An attack on a crewman raises one ship-wide alarm
    (`WGCrewSystem.AnswerAttack`, which also takes a crewman down or a tamperer), told to numob through
    `MobSensesSystem.Report`; the crew's alert reads `MobGroupContactEvent` instead of polling senses.
  - Skill is a tuning trait per level (`WGCrewSkillGreen` to `WGCrewSkillElite` in
    `Resources/Prototypes/_WG/NpcCrew/skills.yml`), added through `MobCollectTraitsEvent` for the crewman's
    effective skill: `MobAim` miss chances, `MobMorale` base, whether and how often `MobItemUse` treats his own wounds
    mid-fight (veterans and elites, once a minute), `MobSquad.Hunters`, whether he can lead a rally
    (`MobSquad.Rallies`, from Regular) and whether he covers held hostiles (`MobOverwatch.Enabled`, from Regular).
    Spawners that set his skill go through `WGCrewSystem.Apply` or the crew setup's mission, which call
    `NumobSystem.ReapplyTraits`. `MobInventory.Bottomless` for a crewman whose ammunition never runs out is set as the
    traits go on. `MobDifficulty` scales the result like any mob's.
  - `CrewBody` zeroes morale's regroup and flee and the squad's waves retreat and rout, so numob never makes a
    crewman run or give up. Its squad retreats by rally instead (`retreatMode: Rally`): a crew losing a boarding
    fight musters at the rally point `WGCrewMusterSystem` picks, holds and pushes together. A ship's surrender is a
    stand-down command (`WGShipSurrenderSystem`). They take cover when suppressed and get out of fire and bad air
    (`MobHazard`), stopping short of a tile that would hurt them while not fighting.
  - Drawing and holstering are numob's (`MobInventory.DrawSlots` on `CrewBody`, `MobDrawWeaponOperator`,
    `MobHolsterWeaponOperator`), and so are reloads (`MobReloadOperator`, magazines in slots and webbing included)
    and rearming (`WGNumobRearmCompound`): a dry drawn gun goes back to its slot and the next weapon comes out, and a
    crewman with no weapon in hand or slot picks up a gun, else a melee weapon. The crew only say "engage" and
    "empty". Semi-automatic fire keeps a person's pace (`MobAim.SemiAutoInterval`).
  - Out of a fight a hurt crewman treats himself (`MobItemUse.TreatsCalm`), in bad air he goes on internals
    (`MobEva`; void kits, low tanks and canister refills answer `MobEvaCheckEvent` in `WGCrewEvaSystem`), a guard's
    round comes through `MobPatrolPointsEvent` and a crew with work stays awake through `NPCStayAwakeEvent`.
  - Their allies (`MobAllyCheckEvent`) are those their own weapons spare (`WGCrewFriendlyFireSystem.IsCrewAlly`), so
    they hold fire for an authorized visitor and shoot a hostile one whatever his faction. Kit and jobs stay the
    crew's.
  - Engagement is `MobRules.Engagement`, read and written through `WGCrewSystem.GetEngagement`/`SetEngagement`. A
    crewman's post is mirrored into `MobLeash.Home`, so he walks back with `MobPickHomeOperator` (`offGrid: true`),
    leg by leg through docking ports like every point a `MobPointOperator` picks.
  - Crew who never fight and civilian clerks share `WGShelter` and `MobCowerOperator`. The ship module supplies
    the alarm through `WGCrewSystem.Panic` and adds the `WGCrewShelter` bark. The assigned post stays in place.
- A crewman who turns zombie stops being crew: `WGCrewSystem` takes off every NpcCrew component before numob picks
  his family, so he becomes a Zombie, or a plain upstream zombie when numob doesn't run that family.
- Every system that makes a mob hostile to someone claims it in `MobAggroSystem` under its own key (`numob-alert`,
  `numob-wary`, `numob-command`, `numob-grudge`, `crew-security`, `crew-breaking`, `npc-intent`, `judgeline`), with an
  optional expiry. The hostility lasts while any claim does, so the numob alert running out doesn't end what
  boarding security or a rally still holds. Hostility from before the first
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

A director, an event or an admin tool commands a mob through `MobCommandSystem`, the one channel from outside. Any
HTN mob takes commands whose root task carries the command branches, numob or not. This is separate from the squad orders (`MobSquadSystem`), which are the squad's own suppress and advance
calls.

- `Command(mob, MobCommand)` takes one of `MobCommand.MoveTo`, `Retreat`, `Hold`, `Follow`, `Attack` or `StandDown`,
  and `CommandAll` takes a group. A command replaces the one before it, and the mob drops its plan on the next update.
  Repeating an order from the same issuer refreshes its duration and priority. A different issuer goes through the
  normal priority check, even for an identical order. Commands require a living mob, an HTN root with command branches
  (`TakesCommands`) and a valid target or destination. Losing any of these ends the command. A mob a player has taken
  (an actor or a mind) refuses commands, and one taken mid-command drops it. An attack command outranks morale: while
  it lasts, the mob's acting morale and wariness read steady and calm (`MobMoraleSystem.GetActingState`), so it
  neither flees nor regroups; only surrender holds.
- `fight` says whether the mob fights on the way (a retreat doesn't). `duration` ends the command after that long,
  and `issuer` names who gave it, so `Clear(mob, issuer)` only clears that issuer's own command.
- A move or retreat ends once the mob is there, and the point becomes its leash home, so it stays instead of
  walking back. A hold makes its point home too once the mob gets there, and goes on, so a hard leash doesn't blind
  it to hostiles round the point. A move, retreat or hold whose point on the mob's grid has had no path for 3 s fails,
  and so does one that has not come 0.5 m closer in 15 s outside a fight (`StallTime`), which catches a point on
  another map or grid that no path test can judge. A point on a grid docked to the mob's is walked to leg by leg
  through the docking ports (`MobNavigationSystem.Waypoint`), each leg pathed on one grid. Follow ends
  when the target is gone, or dies if it is a mob, so a drone or vehicle can be followed too. An attack makes the
  target known to the mob and claims it hostile (`MobAggroSystem`, `numob-command`) until it is down, then releases
  the claim; a target that hit the mob keeps an alert claim as long as any attacker's would. Stand down releases the
  mob's alert aggro and holds its fight.
- `priority` (`MobCommand.Director` 0, `Encounter` 10, `Surrender` 100): a running command refuses another issuer's
  of lower priority, and `Command` returns false. Another issuer's of higher priority holds the running one
  (`MobCommandComponent.Suspended`) and it resumes once the higher one ends, unless its time ran out or its point or
  target went away meanwhile. An equal one, or any from the same issuer, replaces it. `Clear(mob, issuer)` also drops
  that issuer's held commands. Ship surrender stands crews down at `Surrender`; JudgeLine sends its guards at
  `Encounter`; a player's order (below) is at `Encounter` too.
- `MobCommandEndedEvent` is raised on the mob with the kind, issuer and why it ended (`Done`, `Expired`,
  `Replaced`, `Cleared` or `Failed`), for a held command too when it is dropped.
- Movement orders wake sleeping NPCs and keep them active while travelling. A guard at its post may sleep.
  Cross-grid movement and reachability share the same dock search. It examines up to eight grids and chooses
  the first crossing on a shortest connected route.

A root reads commands with `MobCommandPrecondition` (`kinds`, and optionally `fight` and `atGoal`), and walks with
`WGNumobCommandMoveCompound` (`MobPickCommandPointOperator`, then `MoveToOperator`) or stays with
`WGNumobCommandStayCompound`. Put a stand down, and a move or retreat with `fight: false`, near the top, above the
fight, and gate the fight with `MobCommandPrecondition` `fight: true`, so a move that can't plan doesn't fall through
to it. Put the other moves and holds below the fight, so the mob fights on the way. `WGNumobStandDownCompound` and
`WGNumobMoveNoFightCompound` (both in `WGNumobOpeningCompound`) and `WGNumobCommandGoalCompound` (in
`WGNumobDutyCompound`, which `WGNumobClosingCompound` runs) hold these branches, so every root that uses them takes commands. `TakesCommands` looks
through the root task's subtrees, once per root, for a `MobCommandPrecondition` that names `kinds`; a root without one
refuses commands. A stock tree takes commands by listing these subtrees too, as the cavern people's trees in
`Resources/Prototypes/_WG/CavernEncounters/htn.yml` do.

A root whose work goes on through a stand down opens with `WGNumobWorkOpeningCompound` (hazards and a move without a
fight, no stand down branch) instead of `WGNumobOpeningCompound`, as the crew's `WGCrewCompound` does: every branch
that fights or readies for a fight (taking someone alive, rearming, the fight, the rally and the overwatch) is gated
with `MobCommandPrecondition` and `fight: true` but no `kinds`, which is met unless a command holds the fight, so a
stood-down crewman keeps working. Its fight branch also takes an attack command, which `MobMayFightPrecondition` lets
through whatever the crewman's own rules say.

**Players' orders.** `MobOrdersSystem` puts four orders in a numob mob's verb menu for a player it answers to: follow
me, hold here, stand down and carry on (which lifts the order, so a director's held order resumes). They are commands
under the issuer `numob-order`. Who a mob answers to is a module's call through the broadcast `MobOrderAuthorityEvent`;
nobody by default. A ship crew answers to its Boss (`WGShipCommandSystem.OnOrderAuthority`).

Who commands mobs now:

- Ship surrender (`WGShipSurrenderSystem`, NpcDialogue) stands down the ship's crew and every Numob mob aboard that
  is friendly to them. It issues the order as `surrender <grid>` and clears it when the ship takes its surrender
  back.
- A JudgeLine responder (`WGJudgeLineSystem`) sends each guard it posts after the threat nearest him, as
  `judgeline`, and clears the order when the guards stand down.
- `WGNpcIntentSystem` walks an NPC to its victim and off after a hold-up or a theft with a move that doesn't fight,
  as `npc-intent`, for the phase's time, and clears it when the engagement resets. One whose brain runs the intent
  tree (`holds: true`), such as a cavern raider, walks through that tree instead; one whose tree takes no commands
  stays put.
- A rescued cavern surveyor follows whoever leads him (`Follow`, as `cavern-surveyor`), and a freed trapped miner
  walks out (`MoveTo` without a fight, as `trapped-miner`). Their systems clear their state when the command ends.

Not commands:

- A crewman's post (`WGCrewComponent.Post`) is his standing assignment, not a command: it says which ship is his to
  hold, which decides whom he fights, and where his duty is worked. `WGCrewSystem.SetPost` is its one writer after
  spawning (encounter directors, JudgeLine, the ship roster), and applies it to the blackboard. A guard's patrol leg
  only moves where he walks (`SetPatrolPoint`), not his post. A command may send him elsewhere for a while; the post
  is where he goes back to.
- Remade (`WGRemadeDirectorSystem`) doesn't run numob and its trees have no command branches, so its mobs can't take
  commands: their modes stay their own jobs and keys.

## Building a root task

A root task is an `htnCompound`: branches in priority order, each with preconditions and tasks. A task is a subtree
(`!type:HTNCompoundTask`) or one operator. Subtrees, operators and preconditions are under `Content.Server/_WG/Numob/HTN`
and in `numob.yml`.

Each numob node says which components it needs, with `[NumobRequires(typeof(...))]`, or with `INumobRequirements`
when the answer depends on its fields (an inverted precondition often needs nothing). Operators derive from
`MobOperator`, which refuses to plan when the mob lacks one. `NumobTreeTest` fails a node that does neither.

Nodes for any mob:

- `MobChancePrecondition` - met with `chance` (0 to 1), rolled at each check.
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
  `MinimumIdleTime` and `MaximumIdleTime`). In cover, `breakOnClearShot` ends the wait early if the mob
  has a loaded gun and a visible target with a clear line of sight. The usual ally checks still apply.
- Put the upstream `MoveToOperator` between a find and an act, with `removeKeyOnFinish: false` when a later step
  reads the same coordinates.

A find fails to plan when nothing fits, so its branch is skipped, and that find does not look again for `retry`
seconds; each find in the tree is throttled on its own. Any `MobOperator` can hold itself back the same way with
`HoldRetry` (per mob and node; `MobPickBoltOperator` shares one key across every bolt), and tell a failed plan from
an interrupted one in `PlanShutdown` with `PlanFailed`.
Claims on things and on grid tiles, rejects (for every mob or for one), retry holds and item search holds are all kept
by `MobErrandSystem`, the one claim store: cover points and guards' patrol points claim their tile there
(`TryClaimTile` refuses a tile another mob holds), and seats, work posts, medics' patients, a cook's appliance and
ingredients, carried cargo and pest hunts claim their thing. A claim has a purpose (`MobClaimPurpose`: Treatment,
Sitting, Workplace, Cooking, Transport, Occupancy, Patrol, Hunt), a priority and the assignment revision it was made
for. A higher-priority claim takes the thing over and raises `MobClaimBumpedEvent` on the mob that held it, as a pilot
walking to his seat bumps a crewman on a break; an old plan can only release the claim of its own revision. Claims of
a mob that dies, goes down or is taken by a player stop counting. A data field that names a blackboard key is drawn by
the editor as read or set from its name; mark it `[NumobKey(writes)]` where the name misleads.

A module's own utility consideration derives from `MobUtilityConsideration` and scores itself (`GetScore`), so it
needs no case in `NPCUtilitySystem`, as the crew's `WGTargetOnHomeGridCon` and numob's `MobTargetUnclaimedCon` do.

**Layers.** Every root is built from the shared layers listed at the top of `numob.yml`, with the family's own
branches between them rather than a copy of any layer: `WGNumobOpeningCompound` (or `WGNumobWorkOpeningCompound`),
survival, combat, `WGNumobDutyCompound` (a command's move or hold, a squad's rally, overwatch), the family's work,
`WGNumobHolsterCompound` (puts a drawn weapon back, below anything that draws on purpose, so no work branch starts
by holstering), `WGNumobJobCompound` and `WGNumobQuietCompound`. `WGNumobClosingCompound` runs the last four for a root
with no work of its own. A new layer added to a shared compound reaches every root that lists it.

**When to fight.** A mob with `MobRules` fights only when `MobMayFightPrecondition` allows: always with an attack
command; otherwise as a module answers the broadcast `MobMayFightEvent`, else by `MobRules.Engagement` (`OnSight`,
`WhenAttacked`: only while it remembers being hurt, or `Never`). A module that lets an attacker off before upstream
retaliation remembers him answers `MobForgiveAttackerEvent`. The crew answer both in `WGCrewEngagementSystem`.

**Jobs.** A job kept by its own system (a chef's dish, a medic's patient, a trader's meal, a Remade's order, a
worker's rounds, numob's own `MobEva` walk to air) implements `IMobJob`: a name, a category (`Emergency`, `Duty`,
`Needs`, `Routine`), its steps, the step a mob is at, where that step is done and an assignment `Revision`.
`MobJobSystem` finds every system that implements it. `Stage` and `Goal` only read: they run while HTN plans, for
plans that are thrown away. A job commits in `GoalStarted` and `Act`, and its own update. One branch serves every step
that is walked to: `MobJobPrecondition` (`job`, or `jobs` and `categories` as a filter, and `stages`), then
`MobPickJobGoalOperator` (`targetKey`, and `rangeKey`, filled with the job's range or `defaultRangeKey`), a
`MoveToOperator`, then `MobJobStepOperator` (optional `interval`), which calls the job's `Act` for the step the plan
was made for. A walk or step whose job revision changed under it fails, so a medic sent from one patient to another
never acts on the first, and its `GoalEnded` is skipped. `MobJobFilterOperator` sets a filter the later job nodes
read, so a root lists one shared job compound behind a filter instead of a copy per job. `WGNumobJobCompound` runs the
mob's jobs a category at a time, highest priority first within each. When the plan ends, the job's `GoalEnded` hears
whether it finished, failed or was interrupted by a better plan. `MobJobTest` fails a tree that names a job or step no
system has. With `checkPath` enabled (the default), a failed route lets the planner try the next job in the same
category. Accepting the plan commits `GoalUnreachable` and starts `retry` (2 seconds) only if the assignment,
stage and destination still match. A discarded plan leaves work and orders alone. When the higher-priority job
is reachable again it can interrupt a lower-priority walk through the same branch.
Use `pathfindInPlanning: false` on the following `MoveToOperator` to reuse that path. The destination stays
with the job. A dock crossing can take several plans, and the step only acts on the final leg. The active job
list is cached per mob and tick. Call `Invalidate` on assignment changes. An in-place step must explicitly
implement `CanActInPlace`. A missing target or a rejected path cannot authorize that step.

`expectedJobs` on a family lists the job names that its root must reach. The startup validator follows category,
job and stage filters. Use one terminal compound per branch. The planner appends its children behind any remaining
tasks, so put primitive setup before the subtree. The editor flags sequences that violate this ordering.

Recovery is shared: `MobJobSystem.Unreachable` and `Avoids` keep a per-worker cooldown on a target it couldn't reach
(short when blocked, longer with no path), so the job moves on to its next candidate, and `Stalled` watches progress
toward a goal for every job. `MobJobSystem.Unsettled` says whether a mob is too frightened to work.

**Priorities and interruption.** The opening handles environmental danger and non-fighting moves. Stand-down
stops default combat while the crew work opening allows peaceful duties. Surrender, fear and regroup use the
acting morale and wary states. An attack order overrides ordinary retreat. Crew put urgent air before a grab or
fight, then obey duty orders, treat a patient, refill, recover kit and handle assigned work before stations,
breaks and routine work. Within a category the highest priority job wins. Helm and gunnery stay ship-specific.

Every admitted worker at a shared post produces one result per completed visit. A higher-priority claimant can
displace the lowest priority worker. Cleanup releases only the owner's matching revision. Losing a post or air
source ends the walk. A still-valid assignment can resume after an interruption. Ordered breaks end when recalled.
Use `safePursuit` on senses for humanoids that should hold outside hazardous air and pending blast areas.
`MobItemUse` supplies `combatTreatment` and `safeTreatment` damage fractions. `MobGrenade` can override
`minUnseen` and `groupCooldown` in seconds.

Immediate danger lives in senses until threat memory expires. A wary reaction has its own provocation deadline.
Crew grudges control current hostility. Crew `Struck` timestamps remain independent historical evidence for
AdsIncursion, encounter rewards and bartender orders. Forgiveness must preserve that evidence. NpcIntents retains
its group-scoped boarding grudges, expiry and cooldowns for actors that can run outside Numob.

**Civilian workers.** Spawn `WGMobCivilian` and an anchored `WGCivilianDesk` on the same grid. Inspect the worker with
`numob <uid>`. No maps spawn them automatically. Add chairs, bins and stocked food and drink vendors to exercise the
needs tree in `civilians.yml`.

- `MobCapabilities.skills` is the one skill list (skill name to level). Work posts and crew job eligibility read it,
  and crew roles grant theirs in `roles.yml` (Maintenance, Repair, Cooking, Medicine...), so a worker can cover for a
  missing specialist. A crewman's combat skill tier stays separate (`WGCrewSkills`).
- `MobWorker` sets the shift (five minutes, with up to a minute of `shiftJitter` so workers spawned together don't
  break at once) and the 45-second break. The work board is the one break scheduler, crew included: a module vetoes a
  break through `MobBreakAttemptEvent`, as the crew do while there is work or a fight, and the break itself runs the
  shared `WGNumobNeedsCompound` (bin rubbish, drink, eat, finish what is in hand, sit).
- Add `MobWorkPost` to an anchored object. Set `skill` to restrict who can work there. Workers choose higher priority
  posts first, then the closest free post. The shared claim prevents two workers taking the same post.
- The `Rounds` job walks to the post and stays for `duration` (eight seconds by default). Completion raises
  `MobWorkCompletedEvent` on the post; `MobWorkOutput` makes something there (a desk files paper). The next visit is
  due after `interval` (two minutes by default).
- Commands, breaks and interrupted plans release the post. An unreachable post is released at once and set aside for
  that worker, and the board assigns the next one.
- Crew maintenance runs up to three jobs per crew at once, each with its own worker and target.

**Places, offers and taming.** `MobPlacesSystem` keeps, per grid, the places mobs know by kind (`mobPlaceKind` in
`mob_places.yml`: seats, vending machines, bins, air supplies, and marked-only armories, medical stores and
ammunition): an anchored entity that passes the kind's whitelist (loose ones too for a `loose` kind, as air
supplies), or any entity marked with `MobPlace`.
`MobFindPlaceOperator` (`kind`, `range`, `key`, `coordinatesKey`) picks the nearest free one and claims it while the
plan runs. A player who uses what they hold on a numob mob offers it: modules answer the broadcast `MobOfferEvent`
(payment, a hire, food), and numob answers it for a mob with `MobTame`, which eats food it likes from the hand and
spares the feeder for a while unless the feeder hurts it.

The operators that pick a point to move to are one class each, under `HTN/PrimitiveTasks/Operators/Points`:
`MobPickCoverOperator`, `MobPickFlankOperator`, `MobPickBoltOperator` and the rest; `MobPickHomeOperator` walks home
inside the leash, or with `returning` to go dormant. One `MobFaceOperator` picks the angle to face, its `what` naming
what: the `Alert`, the `Wary` threat, the last seen hostile (`Guard`), a `Glance`, the danger it fled (`Safe`) or the
`SearchOrigin`. Their scoring is in `MobTacticsSystem`. A pick that finds no way changes nothing;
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
  opened, they show the traits that give it. **Hide what Ã¢â‚¬Â¦ never runs** leaves them out.
- Cards word each node as a sentence ("if health below 35%", "Move to Target within MeleeRange"), from the
  templates in `Tools/_WG/Numob/editor/labels.js`, and name each branch after the subtree or last action it runs. A
  new node shows its type name until it gets a wording there; the problems list flags a wording that names a field the
  node no longer has.
- Cards list only the fields set away from their defaults. Blackboard keys show as coloured chips, filled where a node
  sets the key and outlined where it reads it; pointing at one lights up every use of the key in view, and its
  tooltip lists the compounds that set it.
- Clicking a card opens it in the inspector on the right, with typed inputs and the summary from the node's C# doc
  comment. The editor supplies missing or inaccurate upstream summaries in `serve.py`. Cards are dragged to reorder them, a condition onto a branch or step to make it guard that; Delete,
  Alt+Ã¢â€ â€˜/Ã¢â€ â€œ, Ctrl+D, Ctrl+Z and Ctrl+S work on the selected card. Editing a subtree warns when other compounds use it.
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
reports any that would change. `node Tools/_WG/Numob/editor/validate.mjs` runs the problems list without a browser
and fails on any problem; CI runs it in `wg-modules.yml`.

## Rules for changing the root task

Change the root only when the existing components cannot express a behaviour.

- Numob compares branch choices at the first difference. For example, a running plan at [2, 5] outranks
  [4, 0] because branch 2 wins at the root. A plan at [2, 3] can interrupt it. An operator that needs a target
  must stop when that target becomes invalid. A lower-priority idle plan cannot interrupt it.
- A precondition must not change anything. It runs many times a second for plans that are thrown away. Claim or
  reserve things in an operator's `Startup`. An operator's `Plan` only picks; it changes things in `Startup`.
  The one exception is a memo only the same node reads: `HoldRetry` after a search that found nothing, so the next
  replans don't search again.
- A new plan replaces a running one only when its branch is higher up, so a running plan finishes even after its
  precondition turns false.
- Idle is the last branch and has no precondition. The `MobDormant` branches sit at the top, then the morale and
  `MobWary` ones.
- `MoveToOperator` with `shutdownState: PlanFinished` finishes at once, so it is never the last task of a plan.
- A `MoveTo` after a cover pick (`MobPickCoverOperator`, `MobPickFlankOperator` and the others) uses
  `rangeKey: MovementRangeClose`, or the mob stops short of its tile.
- A melee swing's `TargetInRangePrecondition` uses `rangeKey: MobMeleeSwingRange` (a little past `MeleeRange`): the
  check is strict, so with `MeleeRange` a mob whose walk stopped at exactly that range, as on the next tile centre,
  would never swing. The walk itself keeps `MeleeRange`, or a big target such as a vehicle has no spot near enough.
- Tunable numbers go on a component as data fields, never in code.
- Numob is the one brain of the mobs it runs. No other module writes their combat components, aggro or steering;
  they configure numob through traits, events, commands and jobs. `NumobSingleBrainTest` scans `Content.Server/_WG`
  for those writes and fails one outside numob that isn't on its allow-list with a reason: squatters and strangers run
  their own scripted brains, vehicle boarding and cowardice steer only with the HTN off, sentries are turrets, and
  Remade keep their own director and trees on purpose. The ship-scale gunner and pilot brains stay crew-owned jobs.

## Cost

Run `NumobLoadProfileTest` explicitly to measure AI time. The combat cases fail if no sampled mob has a hostile
during the measurement. Each run samples 300 ticks at 30 ticks per second after a 150-tick warmup.

For the integrated branch, see the [four workload comparison](PR_CHECKLIST.md#local-performance-evidence-2026-12-12).
The 100-actor cases remain above the 2 ms target. The owner approved an exception for this PR.

Two earlier local DebugOpt runs on 2026-12-12 gave the ranges below. Those figures combine the Numob
and NPC systems. The current profiler also counts participating gameplay modules.

| Scenario | Awake | AI per tick | Whole tick |
|---|---|---|---|
| 100 idle mobs | 100% | 2.62 to 3.68 ms | 5.90 to 8.27 ms |
| 100 mobs in combat | 91 to 93% | 4.72 to 6.95 ms | 10.96 to 12.72 ms |
| 6 crew and 6 boarders on a moving ship | 100% | 1.13 to 1.23 ms | 3.29 to 4.17 ms |

The target is 2 ms of AI time per tick for 100 awake mobs. Both 100-mob cases exceeded it.
`NPCSystem` and `MobSensesSystem` cost the most during combat. Pathfinding led the idle case.
These are local measurements. Compare runs on the same machine and check the awake and contact counts.

## Todo

- Explore small idle movements between walks and herds that turn together.
- Prototype humanoid mobs that fight in space with an EVA suit or hardsuit, a jetpack and an air tank.
- Family relationships exist (`hostileTo`, `alliedWith`, `spares`) but no family sets any, and nobody has played
  with them yet. Whether they should replace faction relations for numob mobs is still open.
- Explore a director system that manages a grid or area. It should only cover the places, mobs and groups where it
  makes sense: two groups of mobs on two different grids don't need to be balanced against each other.
- Use more known places: civilians find bins and the EVA job finds air supplies through `MobPlacesSystem`, but no
  family's tree goes to an armory, medical store or ammunition when it needs one yet.
- Explore how territorial mobs could spare players who disengage after a warning.
- Consider hive adaptation: hive bodies grow resistant to the damage type the hive takes most, until the player
  switches weapons.
- Consider barks for animal mobs, such as screams or roars when they have the sounds. Maybe emotes for humanoids
  too, or at least a framework that lets devs add emotes and species sounds as barks.
- Consider changing barks in vacuum: the Speech module turns them into whispers that carry about 2 tiles, so a fight
  in a vented area is silent. Radios are not part of this yet.
- Animals on vgroids overheat in vacuum: their bodies reach 329-334 K against a 325 K limit, and they take Heat
  damage until they die. This comes from Wolfgate's temperature system, not numob.
- Research gaps marked todo: ambushes across a line, props, idle fidgets, flocking, a
  cap on live mobs, finding bodies, opening doors on patrol, covering exits and hit-rate rules.
- Syndicate mobs leave their loadout tool on the floor at spawn. The loadout hand pickup fails without numob too.
- Not tested yet: boarding a moving ship, cannon fire, and the overlay as a non-admin.
- Intelligent animal behaviour, such as Xenos: smarter than a normal animal.
- Explore splitting the existing traits into smaller ones for more customisation, or combining ones that are always
  taken together.
- More answers to `MobOfferEvent` beyond taming, such as paying a mercenary off.
- Consider more complex movement and dodging in melee. Zombies may need their own, for example dumb melee against
  smart melee.

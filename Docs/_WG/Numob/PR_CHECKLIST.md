# Numob PR completion checklist

Review baseline `add/numob-tree` at `085816fa98`. This is a proposed merge checklist for generalizing Numob across
mobs, ship crews and civilian workers. Check a box when its acceptance checks pass on the PR head. Record the test,
profile or review evidence in the PR. The follow-ups at the end can ship independently.

**Performance decision, 2026-12-12.** The PR owner approved a documented exception to the 2 ms target for
this PR. Keep the final measurements and remaining costs here. Track further optimization separately, with the
same workloads and the same contact, wakefulness and completed-work checks.

**Finish line.** A new worker can share survival, commands, movement, reservations and work with existing families.
Giving it a trait and a job requires no edit to the shared root. An interrupted worker either resumes valid work or
releases it for someone else. Ship roles retain their own policies and specialist actions. The three demos in
section 5 show that an animal, a multi-phase boss and a service bot can use the same framework.

## 1. Fix behavior and resource ownership first

- [ ] **01 · Preserve task order.** The [HTN planner](../../../Content.Server/NPC/HTN/HTNPlanJob.cs#L68) appends
  child tasks to a queue. Put subtrees last or flatten the sequence in the two seated branches in
  [civilian needs](../../../Resources/Prototypes/_WG/Numob/civilians.yml#L96), the two station branches in
  [crew duties](../../../Resources/Prototypes/_WG/NpcCrew/htn.yml#L412) and the footwork branch in
  [melee](../../../Resources/Prototypes/_WG/Numob/numob.yml#L1807). Verify the real plan seats the worker before
  eating or waiting, readies crew before movement or waiting, and enables footwork during melee. Keep upstream
  planner semantics intact. Flag non-final compounds in Wolfgate's editor and tree tests.

- [ ] **02 · Make crew air errands reachable.** Route `MobEva` through `WGCrewCompound`. Exercise `SafeAir`,
  `Spare` and `Refill` from the actual crew root. Urgent air needs interrupt work, routine refills respect duty
  vetoes, and a medic can still prioritize a patient. Verify a worker reaches the source, completes the errand and
  returns to duty. Test a removed source and a failed path. A temporarily blocked goal must not become an in-place
  action just because `Goal` returned false.

- [ ] **03 · Close every crew work assignment.** Route successful unload, repair and engineer exits through the same
  revision-aware cleanup as [EndJob](../../../Content.Server/_WG/NpcCrew/Systems/WGCrewWorkSystem.cs#L466).
  Check claim acquisition before publishing work. Release claims and progress exactly once without dropping an
  already delivered item. Repair the same wall twice with different workers and reassign delivered cargo.

- [ ] **04 · Invalidate walks on cancellation.** Track assignment identity and stage on every walk. Invalidate the
  active-job cache when work changes. Ending a visit or air errand with no replacement must stop its walk. A late
  path result, retry delay or shutdown from the old assignment must leave the new one alone. Test replacement,
  cancellation, a blocked target and a new emergency using the same shared job node.

- [ ] **05 · Finish meals safely.** Select the exact wrapper or empty container for disposal. Remove the unrestricted
  `anyHeld` fallback from the bin path. Test a worker holding a tool in the other hand, a missing or full bin and
  an interrupted meal. The worker keeps the tool, leaves the seat and resumes useful work without a retry loop.

- [ ] **06 · Share escape behavior.** Provide a common way to get free when movement is required and the game allows
  it. Test a pulled, buckled or contained NPC during flight, danger and ranged combat. Preserve voluntary seating,
  patient transport, surrender and legitimate restraint. An impossible escape must back off.

- [ ] **07 · Test lifecycle cleanup.** Audit retained state in jobs, posts, item use, comms and steering. Clear
  round-owned state on restart and release live assignments on death, player takeover, trait removal and deletion.
  Exercise sleep, waking, revival and two rounds in one server. Check stale claims, delayed callbacks and timers.

## 2. Make the shared extension model work

- [ ] **08 · Isolate trait slots.** Gate injected branches on active trait ownership. If two traits contribute the
  same subtree, either must enable it and it must run only once. Test two otherwise identical mobs, trait removal,
  family change and prototype reload. Reject invalid slots and cycles. Keep ordering deterministic.

- [ ] **09 · Ship one real slot behavior.** Promote crew cowering and shelter into a shared trait and subtree. Use
  the shared wary precondition and teach validation about optional traits. Give the trait to civilians and eligible
  crew. A threatened clerk abandons rounds, flees or cowers, then returns. An unaffected coworker can take the post.
  Keep ship alarm policy in NpcCrew. Verify trader panic and return to trading through the existing
  `WGCowardice → TraderFleeSystem.Spook → MobWary` route before removing any overlap.

- [ ] **10 · Define priority once.** Extract shared survival and fight compounds where the ordering matches. Record
  precedence for hazards, surrender, non-fighting moves, attack, fear, station orders, emergency jobs, duty, needs
  and idle. Test the conflicts, including crew continuing peaceful work under stand-down. Keep category order in the
  tree and job priority within a category. Verify debug output distinguishes the selected job from pending work.

- [ ] **11 · Simplify crew job selection.** Use the shared routine job path for eligible chefs and bartenders.
  Reuse common steps for Grab and redressing wherever their stage, range and cleanup requirements permit. Replace
  per-system break checks with shared busy state while preserving queued orders, role cover, pest hunts and ship
  readiness. Test simultaneous jobs and a forced return to stations. Keep helm, gunnery and mission decisions local.

- [ ] **12 · Unify interruption and recovery.** Share plan cancellation and progress tracking across commands, jobs
  and medic walks. Preserve deferred cancellation during operator execution, moving goals and legitimate waiting.
  Define which assignments resume, restart or release on interruption. Revalidate target, tools and claims on
  return. Test an interrupted repair, a reassigned patient and a suspended order expiring during an override.

- [ ] **13 · Consolidate reservations.** Extend the existing priority and bumping rules to support capacity.
  Replace the work board's parallel assignment index where possible. Specify whether a shared post produces one
  result per visit or per worker. Test capacity two with three workers, two mobs seeking one loose item, a pilot
  reclaiming a seat, and a bumped worker releasing only its old claim.

- [ ] **14 · Give each walk one path owner.** Reuse the path from `MobPickJobGoalOperator` in `MoveToOperator`.
  Count path requests for a fresh same-grid walk and a replan. Share dock routing across eligible goals and keep
  the final destination distinct from the current waypoint. Check existing medic, work and Grab waypoint callers
  before adapting them. Test commands, errands, pursuit, return home and NpcIntents on a rotating docked ship,
  then undock mid-walk. Never act at an intermediate waypoint.

## 3. Remove conflicting sources of truth

- [ ] **15 · Consolidate perception and incident reports.** Expose opt-in neutral sightings and group contact loss.
  Let crew security and alerts consume those results. Share report cooldowns and deduplication where equivalent.
  Keep authorization, ship incidents, headset checks and radio delivery in crew code. Verify an authorized visitor,
  an intruder leaving sight and a ship incident received once. Preserve global stealth reveal behavior.

- [ ] **16 · Separate recent danger from attacker history.** Share the damage attribution check and define the
  difference between current threat, provocation, timed grudge and historical credit. Migrate or explicitly retain
  all three `Struck` readers in AdsIncursion, Encounters and bartender orders. Audit NpcIntents expiry and
  non-Numob behavior before merging records. Test multiple attackers, forgiveness, reward credit and expiry.

- [ ] **17 · Share safety checks and tune by trait.** Apply crew pursuit vetoes for unsafe air and pending blast
  areas to eligible non-crew mobs. Preserve immunity and intentional family exceptions. Consolidate equivalent
  unseen-time, rally-hold and equipment checks. Move shared healing and grenade thresholds into component data.
  Test two families with different settings and verify existing crew friendly-fire and difficulty behavior.

- [ ] **18 · Reduce tree and module coupling.** Move Crew, CrewBody, Traders and CavernRaiders definitions to their
  owning modules without changing IDs. Audit the generic HTN failure backoff under Traders. Consolidate equivalent
  heal, rearm, wait and find branches, preserving fallback paths, search ranges and carried-item behavior. Use
  `MobAlertLevelPrecondition` in a real branch or retire it and correct the guide. Keep specialist roots where they
  express different policy.

## 4. Validate the complete PR

Run the final checks on a build that includes tasks 24–27 and the three demos below.

- [ ] **19 · Validate the authoring workflow.** Extend `MobJobTest` and `NumobRequirementsSystem` to validate list
  filters, stage names, category coverage and expected jobs reachable from each root. Add negative fixtures for
  an unreachable crew air job and an unrelated trait acquiring a slot. Check server-only prototype registration,
  editor summaries, schema freshness and explicit blackboard reads and writes. Round-trip a new worker in the editor.

- [ ] **20 · Make decisions inspectable.** Replace concrete operator scans for combat target ownership, breaks and
  seating with explicit plan metadata or lifecycle hooks. Centralize shared blackboard keys. For watched NPCs,
  record the actual rejected condition, selected branch, claim owner and interruption reason. Inspecting a decision
  must not reroll chance, change reservations or overwrite a chore's target.

- [ ] **21 · Measure cost before and after.** Run the explicit `NumobLoadProfileTest` scenarios on the same machine
  and build configuration. Include 100 idle mobs, 100 in combat, 100 civilians, and six crew with six boarders
  on a moving ship. Record AI and whole-tick time, planning delay, awake/contact counts and completed visits.
  Compare with the [existing measurements](README.md#cost). Target 2 ms of AI per tick for 100 awake mobs.
  If still over, record the remaining cost and obtain an explicit budget decision before calling performance done.

  Profile duplicate path requests first. Then measure sense and cover lookups, hearing range, sleeping EVA updates,
  global morale events, squad scans and per-job stage queries. Preserve visibility, hearing and off-screen duties.
  Retain optimizations that improve measured cost without reducing useful work.

- [ ] **22 · Run end-to-end regressions.** Use `Tools/_WG/Testing/test.ps1` for focused fixtures and the full suite.
  Exercise the real planner through movement, interruption and recovery. Include civilian, crew, trader, raider,
  fauna and legacy-root scenarios, player possession, faction changes and both conversion switches. Keep the
  single-brain test current. Record failures with output and distinguish local results from PR checks.

- [ ] **23 · Verify packaging and handoff.** Build affected projects, start a headless server and check for
  `[ERRO]` and `[FATL]`, run `dotnet run --project Content.YAMLLinter -c Release`, and start a real client to check
  for `Sandbox violation` and prototype errors. Update the guide, examples, generated node schema and module docs.
  Run `python Tools/_WG/Ci/modules.py --write`, `--check` and `--pr-check origin/main`. Complete the PR template,
  changelog, port credits, test instructions and media. Verify checks on the Wolfgate PR.

## 5. Support behavior patterns, boss phases and bot routes

- [ ] **24 · Add reusable behavior patterns.** Let authors define ordered sequences, loops and weighted choices
  in YAML. Track progress per mob across replans. Test two mobs running the same pattern independently and
  interrupt one mid-sequence. Verify it resumes at the intended step or restarts safely if its target is gone.

- [ ] **25 · Add behavioral phases.** Let health thresholds, elapsed time, environmental conditions, Director
  state or external events trigger a change of pattern. Define how competing triggers resolve and whether a
  phase can repeat. Test crossing multiple thresholds at once, healing and interrupting a phase transition.
  Keep Director-specific decisions in the owning module.

- [ ] **26 · Expose Fauna abilities to HTN.** Let a pattern select an existing Fauna action and wait for its
  wind-up and recovery. Preserve cooldowns, range checks and telegraphs. Verify that automatic ability selection
  cannot double-fire a scripted action and that losing a target mid-wind-up leaves the mob able to act again.

- [ ] **27 · Make patrol routes configurable.** Extend `MobPatrol` with ordered, random, looping and ping-pong
  routes, per-waypoint waits and resumable progress. Preserve module-supplied patrol points. Test a blocked
  waypoint and a service call that interrupts a route on a moving grid.

### Demonstrate all three cases

Include spawn instructions and verify each example with the real planner. Record the observed behavior in the PR.

- [ ] **Simple animal.** Configure an animal entirely with existing traits. Show it idling, responding to danger
  and returning to its routine without a custom root or species-specific code.
- [ ] **Multi-phase boss.** Show a recognizable, telegraphed sequence with a recovery window. Trigger a phase
  change and verify the new pattern replaces the old one without overlapping actions.
- [ ] **Service bot.** Show a cleaning bot following a route, leaving it to clean a spill and resuming at the
  expected waypoint without repeating completed work.

## Follow-ups that can ship separately

| Area | Next useful increment |
|---|---|
| Work distribution | Dynamic maintenance, medical and logistics requests, capability matching, tool retrieval and stowing, cooperative jobs and handoffs. |
| Civilian life | Schedules, sleeping, social behavior, personalities, non-combat memory and utility scoring for optional activities. |
| Coordination | Generalized muster geometry, distinct squad orders and roles, shared pack and lurk transitions, an area director and incident-aware barks. |
| Content migration | Port remaining Fauna trees only after parity tests. Trial family relations, warnings and mercy with one family first. |
| Remade migration | Keep the Director in charge of encounter pacing and objectives. Adopt shared patterns for individual creatures in a separate PR. |
| Further consolidation | Evaluate shared seat and facing operators, post versus leash ownership, damage scaling and friendly-fire policies with a second consumer. |
| Operations | Live work-board inspection, larger mixed-population profiles and simulation frequency changes guided by the measurements. |

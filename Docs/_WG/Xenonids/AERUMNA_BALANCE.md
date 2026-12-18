# Aerumna xenonid balance checklist

Keep the opening playable after a coordinated raid. Crews can land and explore from the start. Xenos can leave the hive, change caste, board ships and fight anywhere. No player gains invulnerability or a movement restriction.

## 1. Protect natural hives for the first 30 minutes

- [ ] Use a single round clock for all of Aerumna's natural cores. At 30:00 the window closes even if a core spawned late. Building, replacing or reloading a core cannot extend it. Exclude player-built cores and other planets.
- [ ] Harden the wild core against damage and destruction during maturation. Check explosives, direct deletion by weed killer and other ways to bypass damage. Preserve admin removal and map cleanup. Show the state visually and give the remaining time on examine through Fluent.
- [ ] Delay the surface spire and planet map signal until maturation ends. Keep the cavern entrance and the core accessible. Handle a blocked marker tile without deleting the hive or creating duplicate signals.
- [ ] Withhold Hive Purge and Infestation Bounty targets on Aerumna during maturation. Check offer creation, acceptance and tracking for location leaks. Keep unrelated hunts available.
- [ ] Replace one lost wild brood member every 90 seconds up to the normal capacity. Start on the first loss. Further deaths must not restart that timer. Preserve evolution, ghost takeover and withdrawal bookkeeping. At expiry, return to the ordinary eight-minute replacement rule without a burst of free bodies.

Start with `WGWildHiveDirectorSystem`, `WGWildHiveSystem`, `WGXenoHiveBountySystem` and the contract hunt selection code. The wild core supplies ghost roles. It must keep doing so while hardened.

## 2. Remove the incentive to farm replacement bodies

- [ ] Lower the goo yield of hearts and blood from xenos killed on Aerumna during maturation. Choose the reduction in playtesting. Keep post-window kills at normal yields.
- [ ] Record eligibility when the xeno dies. Moving the body to CC, waiting until 30:00 to dissect it or delaying grinding must not restore full yield. Check revival followed by a new death.
- [ ] Check that the grinder, specimen descriptions and guide agree. Track jelly, plasma, hearts and blood separately. Preserve unrelated research, sale and butchering values unless deliberately rebalanced.

Baseline at `250e8458fb` per item is 15u for blood, 40u for hive plasma and 10u of additional goo per jar of royal jelly once mixed. A level 5 wild core drops seven jars and three plasma samples, worth 190u combined before any dissections. Reproduce the reported four-sample haul and measure the actual beaker contents on the deployed version.

## 3. Rebalance lasers permanently

- [ ] Make armor reduce laser Heat using the caste's effective armor after stance, facing and penetration. Give castes with zero base armor 20% laser resistance. Avoid double counting and preserve explicit resistance bypasses.
- [ ] Change ordinary resin's Heat multiplier from 1.5 to 1.0. Audit shared resin users, including cores, walls and doors. Preserve dedicated incendiary effectiveness and check reflective resin separately.
- [ ] Test real laser hits, mixed damage, full penetration, shields, fire, acid and other non-laser Heat sources. Replace the blanket full-Heat expectation in `XenoBalanceTest` with source-specific cases.

[Later RMC armor changes](https://github.com/RMC-14/RMC-14/pull/10672) cover the Burn group, which also includes Shock, Cold and Caustic here. Keep this pass scoped to the agreed laser and resin changes.

## 4. Evaluate the larva reserve separately

The default player hive starts with zero burrowed larvae. Each of up to two natural cores starts with two Runner or Drone bodies. Those four potential ghost roles are separate from the player hive's queue. The default hive forms on demand. Only qualifying late joins after it exists contribute, at 7.5 per larva early and 7 later. The early threshold currently uses engine time.

- [ ] Playtest the maturation changes with the current reserve first. Compare against a trial that brings the default hive up to two burrowed larvae once, when its first player Queen establishes herself on Aerumna during maturation. This is a proposal, pending a balance decision.
- [ ] In the trial, grant only the shortfall. Never grant again on succession, reconnect, evolution, a second wild core or a rebuilt core. Confirm a queued ghost can actually spawn. Keep existing late-join rates and wild brood capacity unchanged.
- [ ] Check the 15-minute threshold across round restarts. Measure queue waits, claimed bodies, tier availability and Queen sacrifices. Two unused larvae can supply 500 evolution points after minute 15. A stored larva also needs a valid spawn location, so a reserve alone cannot recover a wiped hive.

## 5. Verify the opening and the transition

- [ ] Add NUnit coverage under `Content.IntegrationTests/Tests/_WG/Xenonids` and extend the BioAugments grinder tests. Cover 29:59 and 30:00, late creation, round restart, two simultaneous hives and repeated casualties.
- [ ] Simulate a coordinated early raid and a low-population round with no late joiners. Time the first playable replacement after a wipe. Check whether a crew camping the core can harvest every replacement. Confirm normal hunts, rewards and destruction resume after expiry.
- [ ] Build affected projects, run the focused fixtures via `Tools/_WG/Testing/test.ps1`, inspect headless server errors and real client sandbox logs, run the Release YAML linter and regenerate module docs.

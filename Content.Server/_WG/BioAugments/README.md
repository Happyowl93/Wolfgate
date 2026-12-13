# BioAugments

Dissect a xenonid and grind its sealed blood sample for 15u of black goo. Hearts yield 15/35/75/200u
by tier, a Blood Queen heart yields 350u and a hive plasma sample yields 40u. Grinding consumes the specimen.
Attach an empty vial or beaker to a standard reagent grinder and select Grind. The entire yield must fit.
Use a bluespace beaker for royal hearts. Inject goo with a syringe to refill in round, or use a powered
personal deposit ATM to bank pure goo from a syringe, vial or beaker. One whole unit buys one dose.
Each character can bank 150u independently of the 150u internal reserve. Excess and fractional units
stay in the container. A stage III upgrade spends a full bank.

Mix royal jelly into black goo in a vial or beaker. Each unit of jelly becomes one unit of goo, so a 10u
jar added to 15u from a blood sample gives 25u. The reaction requires some goo to start. Wolfmed blocks
it in the stomach and bloodstream so royal jelly still works as medicine for bioaugmented characters.

Bioaugmented characters absorb injected goo immediately into a separate 150u reserve. Excess is discarded.
Blood draws, transfusions and chemical purges leave stored goo alone. Bleeding costs 1u of goo per 10u of
blood lost, even in small increments. Tune `BleedLossPercent` in `WGBioAugmentSystem.Blood.cs` to change this.
Order a mutagen suppressant crate under Medical at a cargo request computer (3,500 credits for five doses).
Use a dose in hand or apply it to a critical patient to pause powers, upkeep and rejection for 15 minutes.
Bleeding still costs goo and suppression leaves existing injuries in place.
Unadapted bodies become light-sensitive and clear up to 5u every ten seconds, taking poison damage per unit.

In the character creator, open Augments and choose Cyberware or Bioaugments. Organic characters can rewrite
their DNA by selecting a mutation card. All body shapes use the same list. Remove the old loadout and save
before switching paths. Cybernetic traits, autosurgeons and grafts carrying cyberware are incompatible even
during suppression. Losing or transplanting tissue never removes or transfers a mutation. As with cyberware,
survive in your own body or enter cryo to keep your mutations. Death, cloning and respawning forfeit them.

Each mutation costs 25,000 credits and 30 doses, then 75 and 150 doses to evolve. The first primes the reserve
with one dose. Add one, ten or as many as will fit from the bank and confirm to spend credits and goo together.
Removal gives no refund. Banked goo survives loss of mutations and never feeds them automatically.
The shared reserve holds 150 and drains at 5, 15 or 40 doses per hour per mutation. Fourteen fully evolved mutations
exhaust a full reserve in just over 16 minutes before casting or bleeding. Benefits fade on empty. Pain and hunger increase after two minutes,
bleeding and tissue loss begin at five minutes, organ damage at ten and cardiac arrest at fifteen.
Feeding ends rejection but leaves injuries for medics.

At stage III, musculature matches the 15% sprint bonus of S.P.E.E.D legs and improves hauling. Circulatory
redundancy reduces pain gain by 24% (the pain editor gives 25%) and can reverse cardiac arrest. Dermis provides
15% physical resistance and a renewable shell. Regeneration and spectral perception add recovery and scouting.

Adrenal glands grant a six-second sprint boost (10/20/30%, 45s cooldown). Coagulant glands slow the
worst bleeds first (0.5/1/1.5u per second, 60s cooldown). Pulse sense counts living heartbeats through
walls and reports the nearest bearing (6/10/14 meters, 30s cooldown). These actions use the same upkeep
as passive mutations. They switch off when suppressed or empty and keep their hotbar slots.
The HUD cylinder shows the internal reserve, hourly consumption and estimated time before depletion.

## Targeted powers

These six actions also spend internal goo per cast. Select a hotbar action and click a visible point or a
creature within range. A rejected target or insufficient goo leaves the reserve and cooldown intact.
Stage values below run from I to III.

| Power | Effect | Goo | Cooldown |
| --- | --- | --- | --- |
| Spine glands | Fire 1/2/3 barbs for 10 piercing each over 5/7/9 tiles. | 0.5/1/1.5u | 5/4/3s |
| Abducting tendril | Pull a mobile creature from up to 4/6/8 tiles away. | 2u | 20s |
| Symbiotic transfusion | Heal another living creature within 3 tiles for up to 4/6/8 each of blunt, slash and piercing damage. | 3u | 25s |
| Corrosive secretion | Place acid within 6 tiles. Everyone in its 1.5-tile radius takes 3/5/7 caustic damage per second for 4s. | 2u | 18s |
| Amber shroud | Cast within 7 tiles. A 3-tile radius protects all occupants from shots for 6/9/12s. | 4u | 40s |
| Blood boil | Cast within 6 tiles. Other blood-bearing creatures in a 2-tile radius take 3/4/5 heat per second for 6s. | 4u | 35s |

The shroud prevents gunfire and spine volleys from inside. It intercepts incoming projectiles and beams at
creatures, leaving melee and area effects available. Acid checks who is standing in it every second, including
the caster. Blood boil follows those caught in the initial splash. Another cast of equal or greater strength
refreshes it. Both effects can hurt allies. WGBioAugmentSystem.Casts handles targeting and costs.
WGBioSwarmSystem handles shot prevention and impacts on the server and client.

WGBioOrder quotes stages and refills. WGAugmentSystem.TrySettleBio validates orders against the saved profile
and balances. WGBioAugmentSystem handles absorption, bleeding, upkeep and Wolfmed effects. The augment column holds separate
Bio and Goo entries. The active character's HUD and creator read owner-only status. No markings are added.

## Artwork

The suppressant has left and right hand states and the creator uses fourteen mutation icons.
Run `python Tools/_WG/BioAugments/build_sprites.py` with Pillow to rebuild the five RSI packs from layered
pixel grids. The effects pack includes the barbs, tendril, acid and blood splatter. Blood boil attaches
one splatter to each affected character until the last pulse, including after a refresh. Amber shroud uses a
separate 192×192 animation for its six-tile diameter.
Run `python Tools/_WG/BioAugments/build_sounds.py` with NumPy, SciPy and SoundFile to synthesize the six
mono Vorbis cues. The original art and sounds in this module are CC-BY-SA-3.0.

<!-- WOLFGATE-GENERATED START -->
<!-- Generated by python Tools/_WG/Ci/modules.py --write. Don't edit by hand. -->

## Files

### Server

- [`Content.Server/_WG/BioAugments/WGAugmentSystem.BioAugments.cs`](WGAugmentSystem.BioAugments.cs)
- [`Content.Server/_WG/BioAugments/WGBioAugmentSystem.Abilities.cs`](WGBioAugmentSystem.Abilities.cs)
- [`Content.Server/_WG/BioAugments/WGBioAugmentSystem.Blood.cs`](WGBioAugmentSystem.Blood.cs)
- [`Content.Server/_WG/BioAugments/WGBioAugmentSystem.Casts.cs`](WGBioAugmentSystem.Casts.cs)
- [`Content.Server/_WG/BioAugments/WGBioAugmentSystem.cs`](WGBioAugmentSystem.cs)
- [`Content.Server/_WG/BioAugments/WGBioAugmentSystem.Effects.cs`](WGBioAugmentSystem.Effects.cs)

### Shared

- [`Content.Shared/_WG/BioAugments/HumanoidCharacterProfile.BioAugments.cs`](../../../Content.Shared/_WG/BioAugments/HumanoidCharacterProfile.BioAugments.cs)
- [`Content.Shared/_WG/BioAugments/WGBioAugment.cs`](../../../Content.Shared/_WG/BioAugments/WGBioAugment.cs)
- [`Content.Shared/_WG/BioAugments/WGBioMovementSystem.cs`](../../../Content.Shared/_WG/BioAugments/WGBioMovementSystem.cs)
- [`Content.Shared/_WG/BioAugments/WGBioOrder.cs`](../../../Content.Shared/_WG/BioAugments/WGBioOrder.cs)
- [`Content.Shared/_WG/BioAugments/WGBioSwarmSystem.cs`](../../../Content.Shared/_WG/BioAugments/WGBioSwarmSystem.cs)

### Client

- [`Content.Client/_WG/BioAugments/WGAugmentEditor.BioAugments.cs`](../../../Content.Client/_WG/BioAugments/WGAugmentEditor.BioAugments.cs)
- [`Content.Client/_WG/BioAugments/WGBioOverlay.cs`](../../../Content.Client/_WG/BioAugments/WGBioOverlay.cs)

### Integration tests

- [`Content.IntegrationTests/Tests/_WG/BioAugments/BioAugmentEditorTest.cs`](../../../Content.IntegrationTests/Tests/_WG/BioAugments/BioAugmentEditorTest.cs)
- [`Content.IntegrationTests/Tests/_WG/BioAugments/BioAugmentTest.cs`](../../../Content.IntegrationTests/Tests/_WG/BioAugments/BioAugmentTest.cs)

### Prototypes

- [`Resources/Prototypes/_WG/BioAugments/abilities.yml`](../../../Resources/Prototypes/_WG/BioAugments/abilities.yml)
- [`Resources/Prototypes/_WG/BioAugments/bioaugments.yml`](../../../Resources/Prototypes/_WG/BioAugments/bioaugments.yml)

### Localization

- [`Resources/Locale/en-US/_WG/BioAugments/bioaugments.ftl`](../../../Resources/Locale/en-US/_WG/BioAugments/bioaugments.ftl)

### Textures

- [`Resources/Textures/_WG/BioAugments/effects.rsi/`](../../../Resources/Textures/_WG/BioAugments/effects.rsi/)
- [`Resources/Textures/_WG/BioAugments/gauge.rsi/`](../../../Resources/Textures/_WG/BioAugments/gauge.rsi/)
- [`Resources/Textures/_WG/BioAugments/implants.rsi/`](../../../Resources/Textures/_WG/BioAugments/implants.rsi/)
- [`Resources/Textures/_WG/BioAugments/shroud.rsi/`](../../../Resources/Textures/_WG/BioAugments/shroud.rsi/)
- [`Resources/Textures/_WG/BioAugments/suppressant.rsi/`](../../../Resources/Textures/_WG/BioAugments/suppressant.rsi/)

### Audio

- [`Resources/Audio/_WG/BioAugments/acid.ogg`](../../../Resources/Audio/_WG/BioAugments/acid.ogg)
- [`Resources/Audio/_WG/BioAugments/attributions.yml`](../../../Resources/Audio/_WG/BioAugments/attributions.yml)
- [`Resources/Audio/_WG/BioAugments/boil.ogg`](../../../Resources/Audio/_WG/BioAugments/boil.ogg)
- [`Resources/Audio/_WG/BioAugments/shroud.ogg`](../../../Resources/Audio/_WG/BioAugments/shroud.ogg)
- [`Resources/Audio/_WG/BioAugments/spines.ogg`](../../../Resources/Audio/_WG/BioAugments/spines.ogg)
- [`Resources/Audio/_WG/BioAugments/tendril.ogg`](../../../Resources/Audio/_WG/BioAugments/tendril.ogg)
- [`Resources/Audio/_WG/BioAugments/transfusion.ogg`](../../../Resources/Audio/_WG/BioAugments/transfusion.ogg)

### Tools

- [`Tools/_WG/BioAugments/build_sounds.py`](../../../Tools/_WG/BioAugments/build_sounds.py)
- [`Tools/_WG/BioAugments/build_sprites.py`](../../../Tools/_WG/BioAugments/build_sprites.py)

## Non-modular edits

- [`Content.Server/Body/Systems/BloodstreamSystem.cs`](../../Body/Systems/BloodstreamSystem.cs): charge the reserve for actual bleeding
- [`Content.Server/Database/ServerDbBase.cs`](../../Database/ServerDbBase.cs)
  - load the character's bank separately from their tissue
  - read the reserved mutation entry
  - keep the reserve in the same transaction as cyberware
- [`Content.Shared/Preferences/HumanoidCharacterProfile.cs`](../../../Content.Shared/Preferences/HumanoidCharacterProfile.cs): retain the balance and pending bioaugment choices

<!-- WOLFGATE-GENERATED END -->

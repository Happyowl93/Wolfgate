# Carcinoma

Follow the heartbeat in the Gut to a progenitor chamber. Fit a clean beaker or jug to the heart and keep a living crew member within five metres and in sight. Take the container with an empty hand to stop. The heart remembers its progress across containers and crews. Progenitor ichor is a separate reagent from Ichor, vitae and black goo. Bank pure ichor at a powered personal deposit ATM.

`WGProgenitorHeartSystem` starts a wave every 30 seconds of collection. Up to two chambers can be planned per cavern. The first minute yields 60u, the next three bring the total to 350u and the last minute brings it to 500u. Each wave brings five to nine defenders, 10–11 tiles from the heart and at least five tiles from living crew. The pump waits until the whole wave fits under the 16-defender cap and has open floor in sight of the heart.

If the last attendant dies or leaves, the pump pauses. The jug stays attached, surviving defenders remain and armed hazards finish. A returning crew can resume from the same amount. At 500u the heart permanently stops pumping and calling waves. Survivors still fight. The Avatar appears at the start of wave nine and can be taken over by a ghost. Watch for its seven-shot fan and the red four-tile slam warning.

The nearest living Avatar within 12 metres on the same grid gets a health bar with marks at 65% and 30%. `WGAvatarFightSystem` plays the existing combat track Vitae Mass (RudolVe, `WGCombatTrackVitamass`, see [CombatMusic credits](../../../Resources/Audio/_WG/CombatMusic/attributions.yml)) at the player's combat volume. Muting combat music leaves the bar visible. When the Avatar dies, use a knife on its body to take one `WGAvatarNucleus` and one `WGAvatarCrest`. Grind it into an empty vial or beaker for 1u of Avatar extract. Deposit that separately from ichor.

## Roaming predators

The Gut can roll one den of each kind per cavern. Each has a weight of 0.75. Its Numob hunter roams within 24 tiles, prefers isolated prey and leaves one specimen. `WGApexPredatorSystem` handles the haul, the call and the drops. None count towards the heart's defender cap.

| Hunter | Attack | Specimen base value |
| --- | --- | --- |
| [Butcher](../../../Resources/Textures/_WG/Fauna/Mobs/Sojourn/render.rsi/meta.json) | Winds up for 1.5 seconds and hauls the first victim back four tiles. A wall stuns it. | [Hook](../../../Resources/Textures/_WG/Fauna/Objects/Sojourn/render_claw.rsi/meta.json), 18,000 thalers |
| [Choir](../../../Resources/Textures/_WG/Fauna/Mobs/Sojourn/psi_large.rsi/meta.json) | Screams once at half health. Kill it within two seconds or up to three blood leeches emerge nearby. | [Tongue](../../../Resources/Textures/_WG/Fauna/Objects/Sojourn/croaker_tongue.rsi/meta.json), 15,000 thalers |
| [Burrower](../../../Resources/Textures/_WG/Fauna/Mobs/Sojourn/tunneler.rsi/meta.json) | Digs for two seconds and bursts up beside its target. Regroup while it is underground. | [Tooth](../../../Resources/Textures/_WG/Fauna/Objects/Sojourn/helldiver_tooth.rsi/meta.json), 16,000 thalers |

The six sprites above and the [Choir's scream](../../../Resources/Audio/_WG/Fauna/Sojourn/attributions.yml) are existing Sojourn Station assets under CC BY-SA 3.0.

## Expedition orders

The first successful draw posts public proof-of-hunt orders through `WGContractSystem.PostOffer` once per heart, if the board and respective stations exist. Look for them in Contracts on the PDA. The board does not generate sites on quarantined Carcinoma. The orders use [Contracts](../Contracts/README.md) manifest parcels and accept matching specimens from any heart. Normal standing, crew shares and offer expiry apply.

- The Anomalous Lab offers 100,000 thalers before crew adjustments at tier III for one intact conductor ganglion and one broodmother sac. These defenders shed their specimens on death. A grinder instead yields 10u of puncturase from the ganglion or 10u of omnizine from the sac. The specimens have base values of 6,000 and 9,000 thalers.
- The Bench offers a tier IV bounty of 180,000 thalers before crew adjustments for a crew of at least two to deliver the Avatar's crest to Central. The crew keeps the nucleus. The crest has a base value of 30,000 thalers.

The existing CC BY-SA 3.0 art comes from [Polaris](../../../Resources/Textures/_WG/Fauna/Objects/Polaris/surgery.rsi/meta.json), [Virgo](../../../Resources/Textures/_WG/Fauna/Objects/Virgo/egg.rsi/meta.json) and [Sojourn](../../../Resources/Textures/_WG/Fauna/Objects/Sojourn/tahca_antler.rsi/meta.json).

## Chimera mutations

Open Augments → Bioaugments in the character editor. Gastric mantle protects against acid and heat. Reserve marrow reduces stamina damage and serum lost through bleeding. Tendon rupture marks a floor tile in red for 1.5 seconds, then strikes everyone in reach except the caster. All three cost 50/75/125u of ichor. Adaptive carapace and Avatar molt each cost 100/150/250u plus one unit of extract on installation. The carapace learns the dominant physical damage type of each hit for six seconds. Changing weapons can defeat the adaptation.

At one, three and six total Chimera stages the host develops dark veins, chitinous arms and pulsing back limbs. Close examination describes the most pronounced change. Xenonid stages do not count.

Avatar molt grants claws and a sprint bonus for 12 seconds. The host retains its wounds, items and identity. The visible form reuses the Avatar's Sojourn Station `dreaming_king` sprite ([source and CC BY-SA 3.0 credit](../../../Resources/Textures/_WG/Fauna/Mobs/Sojourn/psi_large.rsi/meta.json)). See [BioAugments](../BioAugments/README.md) for deployment, upkeep and loss rules.

The heartbeat quickens at 50u, races at 350u and stops at 500u. At 125u, 250u and 375u the floor raises up to three, four and five pustules respectively, three to nine tiles from the heart. Each swells for three seconds before bursting. Step away or shoot it from a distance. Swapping jugs leaves an armed pustule ticking. These use LivingWorld's surface pimple with a smaller, shorter spore cloud.

From 100u through 450u, the floor alternates acid and tendrils every 50u. Each response marks up to two tiles in each of three bands out to ten metres, rising to three per band at 350u. Crew positions take priority and the tap stays clear. Green patches warn of eight seconds of digestive acid. Red patches warn of tendrils that retract after six seconds. Both give three seconds to move. Catwalks protect against acid. A tendril grabs once for up to two seconds. Use the struggle alert or deal 12 damage to free its catch sooner. The effects reuse the Gut's acid, Carcinoma's tendon vine and the Paradise goliath animation (CC BY-SA 3.0, see `Mobs/Aliens/Asteroid/goliath.rsi`).

A violet synaptic conductor speeds up other pack members from its own heart by 20% within six metres and line of sight. Kill it or take the pack around a corner to break the link. The bonus never stacks and excludes specialists. A broodmother releases up to three swarmers when killed, even if the tap is empty. They share the 16-defender cap. The swarmer uses Ketrai's DS13-2.0 animation in `_WG/Remade/Mobs/swarmer.rsi` (CC BY-SA 3.0).

`heart.yml` sets the cumulative yields and wave order. `defenders.yml` defines the Numob families, using the existing Fauna attacks and artwork from TauCeti and Sojourn. The heart uses `_WG/Carcinoma/progenitor.rsi`. The nucleus uses the /vg/station heart. See the [Fauna credits](../Fauna/README.md) and each RSI's metadata for the original sources and CC BY-SA 3.0 credits.

For an admin test, use `cavernencounters Carcinoma` and `cavernencounters goto <number>` for a `WGProgenitorChamber`, or spawn `WGProgenitorHeart` on a clear floor with twelve tiles free on every side. Bring three empty jugs for a full extraction.

<!-- WOLFGATE-GENERATED START -->
<!-- Generated by python Tools/_WG/Ci/modules.py --write. Don't edit by hand. -->

## Files

### Server

- [`Content.Server/_WG/Carcinoma/WGApexPredatorComponent.cs`](WGApexPredatorComponent.cs)
- [`Content.Server/_WG/Carcinoma/WGApexPredatorSystem.cs`](WGApexPredatorSystem.cs)
- [`Content.Server/_WG/Carcinoma/WGProgenitorHeartComponent.cs`](WGProgenitorHeartComponent.cs)
- [`Content.Server/_WG/Carcinoma/WGProgenitorHeartSystem.cs`](WGProgenitorHeartSystem.cs)

### Shared

- [`Content.Shared/_WG/Carcinoma/WGHeartAvatarComponent.cs`](../../../Content.Shared/_WG/Carcinoma/WGHeartAvatarComponent.cs)

### Client

- [`Content.Client/_WG/Carcinoma/WGAvatarFightSystem.cs`](../../../Content.Client/_WG/Carcinoma/WGAvatarFightSystem.cs)
- [`Content.Client/_WG/Carcinoma/WGAvatarHealthOverlay.cs`](../../../Content.Client/_WG/Carcinoma/WGAvatarHealthOverlay.cs)

### Integration tests

- [`Content.IntegrationTests/Tests/_WG/Carcinoma/ApexPredatorTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Carcinoma/ApexPredatorTest.cs)
- [`Content.IntegrationTests/Tests/_WG/Carcinoma/AvatarFightTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Carcinoma/AvatarFightTest.cs)
- [`Content.IntegrationTests/Tests/_WG/Carcinoma/AvatarMoltTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Carcinoma/AvatarMoltTest.cs)
- [`Content.IntegrationTests/Tests/_WG/Carcinoma/ChimeraAppearanceTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Carcinoma/ChimeraAppearanceTest.cs)
- [`Content.IntegrationTests/Tests/_WG/Carcinoma/ChimeraMutationTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Carcinoma/ChimeraMutationTest.cs)
- [`Content.IntegrationTests/Tests/_WG/Carcinoma/HeartExpeditionTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Carcinoma/HeartExpeditionTest.cs)
- [`Content.IntegrationTests/Tests/_WG/Carcinoma/ProgenitorHeartTest.cs`](../../../Content.IntegrationTests/Tests/_WG/Carcinoma/ProgenitorHeartTest.cs)

### Prototypes

- [`Resources/Prototypes/_WG/Carcinoma/apex.yml`](../../../Resources/Prototypes/_WG/Carcinoma/apex.yml)
- [`Resources/Prototypes/_WG/Carcinoma/defenders.yml`](../../../Resources/Prototypes/_WG/Carcinoma/defenders.yml)
- [`Resources/Prototypes/_WG/Carcinoma/expedition.yml`](../../../Resources/Prototypes/_WG/Carcinoma/expedition.yml)
- [`Resources/Prototypes/_WG/Carcinoma/heart.yml`](../../../Resources/Prototypes/_WG/Carcinoma/heart.yml)
- [`Resources/Prototypes/_WG/Carcinoma/mutations.yml`](../../../Resources/Prototypes/_WG/Carcinoma/mutations.yml)

### Localization

- [`Resources/Locale/en-US/_WG/Carcinoma/apex.ftl`](../../../Resources/Locale/en-US/_WG/Carcinoma/apex.ftl)
- [`Resources/Locale/en-US/_WG/Carcinoma/expedition.ftl`](../../../Resources/Locale/en-US/_WG/Carcinoma/expedition.ftl)
- [`Resources/Locale/en-US/_WG/Carcinoma/heart.ftl`](../../../Resources/Locale/en-US/_WG/Carcinoma/heart.ftl)
- [`Resources/Locale/en-US/_WG/Carcinoma/mutations.ftl`](../../../Resources/Locale/en-US/_WG/Carcinoma/mutations.ftl)

### Textures

- [`Resources/Textures/_WG/Carcinoma/progenitor.rsi/`](../../../Resources/Textures/_WG/Carcinoma/progenitor.rsi/)

## Non-modular edits

None.

<!-- WOLFGATE-GENERATED END -->

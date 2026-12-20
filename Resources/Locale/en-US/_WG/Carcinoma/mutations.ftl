wg-bio-xenonid-group = Xenonid mutations
wg-chimera-group = Chimera mutations
wg-chimera-ichor = Progenitor ichor
wg-chimera-install = Acquire for { $fee } thalers + { $ichor }u ichor ({ $rate } serum/h)
wg-chimera-upgrade = Evolve for { $ichor }u ichor ({ $rate } serum/h)
wg-chimera-mantle = Visceral Recoil
wg-chimera-mantle-desc = A ring of muscle snaps outward. Fling nearby creatures, including allies, 2/3/4 tiles away. Radius 2.5 tiles. Costs 4u of serum. Recharges in 24s.
ent-WGActionVisceralRecoil = { wg-chimera-mantle }
    .desc = { wg-chimera-mantle-desc }
ent-WGBioCastRecoil = { wg-chimera-mantle }
ent-WGChimeraShockwave = visceral shockwave

wg-chimera-marrow = Marrow Vault
wg-chimera-marrow-desc = Launch yourself up to 4/5/6 tiles across open ground. A tendon stretches behind you and snaps. Costs 3u of serum. Recharges in 18s.
ent-WGActionMarrowVault = { wg-chimera-marrow }
    .desc = { wg-chimera-marrow-desc }
ent-WGActionMarrowVaultII = { wg-chimera-marrow }
    .desc = { wg-chimera-marrow-desc }
ent-WGActionMarrowVaultIII = { wg-chimera-marrow }
    .desc = { wg-chimera-marrow-desc }
ent-WGBioCastVault = { wg-chimera-marrow }
ent-WGChimeraAnchor = severed tendon

wg-chimera-carapace = Rib Rampart
wg-chimera-carapace-desc = Grow a breakable wall of ribs up to three tiles wide for 4/6/8 seconds. Blocks movement and gunfire. Range 5 tiles. Costs 6u of serum. Recharges in 40s.
wg-chimera-rampart-blocked = Pick a clear patch of floor in sight.
ent-WGActionRibRampart = { wg-chimera-carapace }
    .desc = { wg-chimera-carapace-desc }
ent-WGBioCastRampart = { wg-chimera-carapace }
ent-WGChimeraRibs = rib rampart
    .desc = Interlocking ribs sprout from a knot of muscle. Break them or wait for the flesh to give way.
ent-WGChimeraRibBreak = splintering ribs

wg-chimera-rupture = Tendon rupture
wg-chimera-rupture-desc = Mark a floor tile up to 6 tiles away. After 1.5s, tendons deal 20/30/40 piercing damage to everyone but you within 1.5 tiles, including allies. Costs 4u of serum. Recharges in 25s.
wg-chimera-rupture-floor = Pick an open floor tile on the same grid.
ent-WGActionChimeraRupture = { wg-chimera-rupture }
    .desc = { wg-chimera-rupture-desc }
ent-WGBioCastRupture = { wg-chimera-rupture }
ent-WGChimeraRuptureWarning = bulging tendons
    .desc = The floor is about to split open!
ent-WGChimeraRuptureStrike = ruptured tendons

wg-chimera-molt = Predatory Metamorphosis
wg-chimera-molt-desc = Grow claws for 12 seconds. Your own strikes replace held weapons and gain 12/18/24 slash damage. You sprint 15% faster unless adrenaline gives you more. You cannot fire guns. Costs 10u of serum and ends if you run dry. Recharges in 90s.
wg-chimera-molt-low = You need more than 10u of serum to sustain the molt.
wg-chimera-molt-start = Claws curl over your hands. Your pulse quickens.
wg-chimera-molt-end = The claws draw back into your skin.
wg-chimera-molt-gun = Your claws are too thick to pull the trigger.
ent-WGActionChimeraMolt = { wg-chimera-molt }
    .desc = { wg-chimera-molt-desc }
ent-WGBioCastMolt = { wg-chimera-molt }

wg-chimera-veins = Dark red veins branch across their skin.
wg-chimera-chitin = Jagged plates of chitin jut from their upper arms.
wg-chimera-growths = Segmented limbs sprout from their back. The flesh between the plates pulses.

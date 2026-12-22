# Organs players can pick in the character studio (wgOrganOption).
wg-organ-nitrogen-lungs = Nitrogen lungs
wg-organ-nitrogen-lungs-desc = You breathe nitrogen, and carbon dioxide doesn't hurt you.
wg-organ-nitrogen-lungs-limit = Oxygen is toxic to you, so you need a mask and a nitrogen tank in ordinary air. You can hold your breath to eat.
wg-organ-verdant-lungs = Verdant lungs
wg-organ-verdant-lungs-desc = You breathe carbon dioxide as well as oxygen.
wg-organ-verdant-lungs-limit = None beyond the points.
wg-organ-plasma-lungs = Plasma lungs
wg-organ-plasma-lungs-desc = You breathe plasma, and it doesn't poison you.
wg-organ-plasma-lungs-limit = Oxygen is toxic to you, and only plasma keeps you alive. You need a mask and a plasma tank everywhere, and a double tank lasts about 15 minutes. You can hold your breath to eat.
wg-organ-small-stomach = Small stomach
wg-organ-small-stomach-desc = Your stomach holds half as much.
wg-organ-small-stomach-limit = You have to eat and drink little and often.
wg-organ-night-eyes = Night eyes
wg-organ-night-eyes-desc = You can turn night vision on and off.
wg-organ-night-eyes-limit = Flashes blind you for twice as long.
wg-organ-venom-gland = Venom gland
wg-organ-venom-gland-desc = Ready it, and your next unarmed hit within 5 seconds injects venom.
wg-organ-venom-gland-limit = It holds three strikes and refills slowly while you are fed. Everyone nearby sees and hears you ready it.
wg-organ-silk-gland = Silk gland
wg-organ-silk-gland-desc = You can spin silk.
wg-organ-silk-gland-limit = Spinning makes you hungry.
wg-organ-flight-muscles = Flight muscles
wg-organ-flight-muscles-desc = You can fly between levels.
wg-organ-flight-muscles-limit = Needs wings that show. Flying tires you, and you can't fly in a hardsuit.
wg-organ-moved-heart = Heart elsewhere
wg-organ-moved-heart-desc = Your heart sits in another part of your body.
wg-organ-moved-heart-limit = If that part comes off, you lose your heart with it.
wg-organ-moved-lungs = Lungs elsewhere
wg-organ-moved-lungs-desc = Your own lungs sit in another part of your body.
wg-organ-moved-lungs-limit = If that part comes off, you lose your lungs with it.
wg-organ-moved-liver = Liver elsewhere
wg-organ-moved-liver-desc = Your liver sits in another part of your body.
wg-organ-moved-liver-limit = If that part comes off, you lose your liver with it.
wg-organ-moved-stomach = Stomach elsewhere
wg-organ-moved-stomach-desc = Your stomach sits in another part of your body.
wg-organ-moved-stomach-limit = If that part comes off, you lose your stomach with it.
wg-organ-moved-kidneys = Kidneys elsewhere
wg-organ-moved-kidneys-desc = Your kidneys sit in another part of your body.
wg-organ-moved-kidneys-limit = If that part comes off, you lose your kidneys with it.

wg-organ-setting-venom = Venom
wg-organ-setting-venom-WGVenomSlow = Slow venom

wg-reagent-venom-slow = slow venom
wg-reagent-venom-slow-desc = Venom from a gland in a living body. It works slowly and hurts all the while.

# Why an organ can't be picked.
wg-organ-reason-biotype = Only a flesh body can have this.
wg-organ-reason-species = Your species has this or better already.
wg-organ-reason-slot = Your body has no such organ.
wg-organ-reason-augment = An augment fills this organ's place.
wg-organ-reason-conflict = It can't be combined with { $other }.
wg-organ-reason-host = No part of your body can hold it.
wg-organ-reason-points = It costs more points than you have left.
wg-organ-reason-active = You have as many organs with an ability as you may.

wg-organ-loadout-restriction = Your character breathes something else.

# In play.
wg-winged-flight-hardsuit = Your wings can't move in a hardsuit.
wg-winged-flight-wingless = You have no wings to fly with.
wg-hold-breath-start = You hold your breath.
wg-hold-breath-stop = You breathe again.
wg-hold-breath-gave-out = You can't hold your breath any longer!
wg-hold-breath-cant = You are too short of breath to hold it.

wg-strike-empty = Your venom gland is empty.
wg-strike-blocked-bite = You can't bite with your mouth covered.
wg-strike-blocked-claw = Your gloves cover your claws.
wg-strike-blocked-kick = Your shoes cover your spurs.
wg-strike-blocked-sting = Your hardsuit covers your stinger.
wg-strike-blocked-skin = Your clothes cover your skin.
wg-strike-ready-bite = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "bare", "bares") } venomous fangs!
wg-strike-ready-claw = Venom wells from { THE($user) }'s claws!
wg-strike-ready-kick = Venom wells from the spurs on { THE($user) }'s heels!
wg-strike-ready-sting = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "raise", "raises") } a dripping stinger!
wg-strike-ready-skin = Venom beads on { THE($user) }'s skin!
wg-strike-hit-bite = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "sink", "sinks") } venomous fangs into { THE($target) }!
wg-strike-hit-claw = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "rake", "rakes") } { THE($target) } with venomous claws!
wg-strike-hit-kick = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "drive", "drives") } venomous spurs into { THE($target) }!
wg-strike-hit-sting = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "sting", "stings") } { THE($target) }!
wg-strike-hit-skin = The venom on { THE($user) }'s skin burns { THE($target) }!
wg-strike-examine-bite = { CAPITALIZE(SUBJECT($user)) } { CONJUGATE-HAVE($user) } hollow fangs.
wg-strike-examine-claw = { CAPITALIZE(SUBJECT($user)) } { CONJUGATE-HAVE($user) } hollow claws.
wg-strike-examine-kick = { CAPITALIZE(SUBJECT($user)) } { CONJUGATE-HAVE($user) } hollow spurs on { POSS-ADJ($user) } heels.
wg-strike-examine-sting = { CAPITALIZE(SUBJECT($user)) } { CONJUGATE-HAVE($user) } a stinger.
wg-strike-examine-skin = { CAPITALIZE(POSS-ADJ($user)) } skin glistens with something.

# Bystander popups for the surgery step.
surgery-popup-step-WGSurgeryStepMakeOrganRoom = { $user } is making room for an organ in { $target }'s { $part }.

# The character studio's Organs mode.
wg-character-studio-mode-organs = Organs
wg-character-studio-mode-organs-tooltip = Pick organs and the parts they go in (Shift+6).
wg-character-studio-hint-organs = Click a part to list what fits it. Drag an organ to another part to move it.
wg-character-studio-wing = Is a wing
wg-character-studio-wing-tooltip = Flight muscles need a part that is a wing. It does nothing without them.
wg-character-studio-chip-wing = wing
wg-organ-creator-button = Organs: { $count ->
    [0] the species' own
    [one] 1 picked
   *[other] { $count } picked
}
wg-organ-creator-tooltip = Pick what your character's organs do: what it breathes, a venom gland, wings that fly and more.
wg-organ-points = { $left ->
    [one] 1 point left
   *[other] { $left } points left
}, abilities { $active }/{ $max }
wg-organ-points-tooltip = You have { $budget } points. Drawbacks give back up to { $refund } more.
wg-organ-cost = { $cost ->
    [0] free
    [one] 1 point
   *[other] { $cost } points
}
wg-organ-add = Add
wg-organ-remove = Remove
wg-organ-random = Random places
wg-organ-random-tooltip = Put each organ you picked in a random part that can hold it.
wg-organ-random-none = Pick an organ first.
wg-organ-filter = Only what fits: { $part }
wg-organ-filter-clear = Show all
wg-organ-host = Goes in
wg-organ-host-cost = { $part } (+{ $cost })
wg-organ-vital = If you lose this part ({ $part }), you lose the organ with it, and that can kill you.
wg-organ-task = { $organ }: { $reason }
wg-organ-task-host = The part it was in can't hold it. Move it to another.
wg-organ-task-wings = It needs wings that show. Wear a wing marking, or mark a part of your custom body as a wing.
wg-organ-task-points = Your organs cost more points than you have. The most expensive won't be kept.
wg-organ-task-active = Only { $max } organs with an ability will be kept.
wg-organ-group-breathing = Breathing
wg-organ-group-digestion = Digestion
wg-organ-group-senses = Senses
wg-organ-group-glands = Glands
wg-organ-group-movement = Movement
wg-organ-group-placement = Your own organs, elsewhere
wg-organ-strike-bite = Here you bite with it. A mask or a closed helmet blocks it.
wg-organ-strike-claw = Here you claw with it. Gloves block it.
wg-organ-strike-kick = Here you kick with it. Shoes block it.
wg-organ-strike-sting = Here you sting with your tail. A hardsuit blocks it.
wg-organ-strike-skin = Here it poisons whoever hits you unarmed. Anything worn over your clothes blocks it.
wg-organ-place-head = Head
wg-organ-place-chest = Torso
wg-organ-place-leftarm = Left arm
wg-organ-place-rightarm = Right arm
wg-organ-place-lefthand = Left hand
wg-organ-place-righthand = Right hand
wg-organ-place-leftleg = Left leg
wg-organ-place-rightleg = Right leg
wg-organ-place-leftfoot = Left foot
wg-organ-place-rightfoot = Right foot
wg-organ-place-tail = Tail
wg-organ-place-segment = Segment
wg-organ-breath-oxygen = Oxygen
wg-organ-breath-nitrogen = Nitrogen
wg-organ-breath-water = Water vapour
wg-organ-breath-plasma = Plasma
metabolizer-type-wg-plasma = Plasma breather
alerts-wg-low-plasma-name = [color=red]Low Plasma[/color]
alerts-wg-low-plasma-desc = There is [color=red]not enough plasma[/color] in the air you are breathing. Put on [color=green]internals[/color].

# Lines of the body stats.
wg-body-rig-stats-organs = Organs
wg-body-rig-stat-breathes = Breathes
wg-body-rig-stat-breathes-value = { $name }
wg-body-rig-stat-breathes-tooltip = The gas your character needs. Its survival box holds this gas.
wg-body-rig-stat-organ = { $name }
wg-body-rig-stat-organ-value = { $sign ->
    [minus] gives { $number }
   *[plus] costs { $number }
}
wg-body-rig-stat-organ-tooltip = The points this organ costs or gives back.

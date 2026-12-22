# Organs players can pick in the character studio (wgOrganOption).
wg-organ-nitrogen-lungs = Nitrogen lungs
wg-organ-nitrogen-lungs-desc = Breathes nitrogen. CO2 is harmless to you.
wg-organ-nitrogen-lungs-limit = Oxygen is poison to you. In normal air you need a mask and a nitrogen tank, and you'll have to hold your breath to eat.
wg-organ-verdant-lungs = Verdant lungs
wg-organ-verdant-lungs-desc = Breathes both oxygen and CO2.
wg-organ-verdant-lungs-limit = No drawbacks.
wg-organ-plasma-lungs = Plasma lungs
wg-organ-plasma-lungs-desc = Breathes plasma. It won't poison you.
wg-organ-plasma-lungs-limit = Oxygen is poison to you. You need a mask and a plasma tank everywhere you go, and you'll have to hold your breath to eat. A double tank lasts about 15 minutes.
wg-organ-small-stomach = Small stomach
wg-organ-small-stomach-desc = Half the room for food and drink.
wg-organ-small-stomach-limit = Smaller meals, and more of them.
wg-organ-night-eyes = Night eyes
wg-organ-night-eyes-desc = Night vision you can switch on and off.
wg-organ-night-eyes-limit = Flashes blind you for twice as long.
wg-organ-venom-gland = Venom gland
wg-organ-venom-gland-desc = Ready it, then land an unarmed hit within 5 seconds to inject venom.
wg-organ-venom-gland-limit = Good for three strikes. Refills slowly, and only if you eat. People nearby can see and hear you ready it.
wg-organ-silk-gland = Silk gland
wg-organ-silk-gland-desc = Lets you spin silk.
wg-organ-silk-gland-limit = Spinning makes you hungry.
wg-organ-flight-muscles = Flight muscles
wg-organ-flight-muscles-desc = Lets you fly between levels.
wg-organ-flight-muscles-limit = Requires visible wings. Drains stamina and doesn't work in a hardsuit.
wg-organ-moved-heart = Displaced heart
wg-organ-moved-heart-desc = Puts your heart in a different body part.
wg-organ-moved-heart-limit = If that part gets cut off, your heart goes with it.
wg-organ-moved-lungs = Displaced lungs
wg-organ-moved-lungs-desc = Puts your lungs in a different body part.
wg-organ-moved-lungs-limit = If that part gets cut off, your lungs go with it.
wg-organ-moved-liver = Displaced liver
wg-organ-moved-liver-desc = Puts your liver in a different body part.
wg-organ-moved-liver-limit = If that part gets cut off, your liver goes with it.
wg-organ-moved-stomach = Displaced stomach
wg-organ-moved-stomach-desc = Puts your stomach in a different body part.
wg-organ-moved-stomach-limit = If that part gets cut off, your stomach goes with it.
wg-organ-moved-kidneys = Displaced kidneys
wg-organ-moved-kidneys-desc = Puts your kidneys in a different body part.
wg-organ-moved-kidneys-limit = If that part gets cut off, your kidneys go with it.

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
wg-winged-flight-hardsuit = You can't fly in a hardsuit.
wg-winged-flight-wingless = You can't fly without wings.
wg-hold-breath-start = You hold your breath.
wg-hold-breath-stop = You start breathing again.
wg-hold-breath-gave-out = You can't hold your breath anymore!
wg-hold-breath-cant = You're too out of breath.

wg-strike-empty = Your venom gland is empty.
wg-strike-blocked-bite = You can't bite with your mouth covered.
wg-strike-blocked-claw = You can't claw with gloves on.
wg-strike-blocked-kick = You can't use your spurs with shoes on.
wg-strike-blocked-sting = You can't sting in a hardsuit.
wg-strike-blocked-skin = Your clothes are in the way.
wg-strike-ready-bite = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "bare", "bares") } { POSS-ADJ($user) } fangs!
wg-strike-ready-claw = { CAPITALIZE(THE($user)) }'s claws drip with venom!
wg-strike-ready-kick = { CAPITALIZE(THE($user)) }'s heel spurs drip with venom!
wg-strike-ready-sting = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "raise", "raises") } { POSS-ADJ($user) } stinger!
wg-strike-ready-skin = { CAPITALIZE(THE($user)) }'s skin oozes venom!
wg-strike-hit-bite = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "bite", "bites") } { THE($target) } with venomous fangs!
wg-strike-hit-claw = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "claw", "claws") } { THE($target) } with venomous claws!
wg-strike-hit-kick = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "kick", "kicks") } { THE($target) } with venomous spurs!
wg-strike-hit-sting = { CAPITALIZE(THE($user)) } { CONJUGATE-BASIC($user, "sting", "stings") } { THE($target) }!
wg-strike-hit-skin = { CAPITALIZE(THE($user)) }'s venom burns { THE($target) }!
wg-strike-examine-bite = { CAPITALIZE(SUBJECT($user)) } { CONJUGATE-HAVE($user) } hollow fangs.
wg-strike-examine-claw = { CAPITALIZE(SUBJECT($user)) } { CONJUGATE-HAVE($user) } hollow claws.
wg-strike-examine-kick = { CAPITALIZE(SUBJECT($user)) } { CONJUGATE-HAVE($user) } hollow spurs on { POSS-ADJ($user) } heels.
wg-strike-examine-sting = { CAPITALIZE(SUBJECT($user)) } { CONJUGATE-HAVE($user) } a stinger.
wg-strike-examine-skin = { CAPITALIZE(POSS-ADJ($user)) } skin looks slimy.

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
wg-organ-vital = Losing this part ({ $part }) means losing the organ too, which can kill you.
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
wg-organ-group-placement = Displaced organs
wg-organ-strike-bite = Used as a bite. Blocked by masks and closed helmets.
wg-organ-strike-claw = Used as a claw. Blocked by gloves.
wg-organ-strike-kick = Used as a kick. Blocked by shoes.
wg-organ-strike-sting = Used as a tail sting. Blocked by hardsuits.
wg-organ-strike-skin = Poisons anyone who hits you unarmed. Blocked by anything worn over your clothes.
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

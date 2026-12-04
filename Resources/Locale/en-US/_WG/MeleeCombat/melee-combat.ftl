wg-melee-too-tired = You're too winded.
wg-melee-evaded = { CAPITALIZE(THE($target)) } slips the blow!
wg-melee-guard-broken-self = Your guard breaks!
wg-melee-guard-broken = { CAPITALIZE(THE($target)) } loses { POSS-ADJ($target) } guard!
wg-melee-interrupted-self = Your swing is knocked aside!
wg-melee-interrupted = { CAPITALIZE(THE($target)) } is knocked out of { POSS-ADJ($target) } swing!
wg-melee-parried = { CAPITALIZE(THE($target)) } parries { THE($attacker) }!
wg-melee-deflected = { CAPITALIZE(THE($target)) } turns aside { THE($attacker) }'s heavy blow!
wg-melee-clash = { CAPITALIZE(THE($attacker)) } and { THE($target) } clash!
wg-melee-clash-won = { CAPITALIZE(THE($winner)) } knocks { THE($loser) } off guard!
wg-melee-windup = { CAPITALIZE(THE($user)) } winds up a heavy blow with { THE($weapon) } ({ $mode })!
wg-melee-windup-plain = { CAPITALIZE(THE($user)) } winds up a heavy blow with { THE($weapon) }!
wg-melee-feint-cooldown = You can't feint again so soon.
wg-melee-dodge-weightless = No footing to dodge.
wg-melee-feint-committed = Too late to feint: the blow is committed.
wg-melee-feinted = { CAPITALIZE(THE($target)) } falls for a feint by { THE($user) }!
wg-melee-mode-single = This weapon has only one way to strike.
wg-melee-mode-mid-windup = Not mid-swing: a heavy keeps the mode it was wound up in.
wg-melee-mode = { $mode }: { $description }
wg-melee-mode-hud-caption = { $count ->
    [1] Attack mode
   *[other] Attack mode { $index }/{ $count }
}
wg-melee-mode-hud-tooltip = { $mode }: { $description }
    Modes: { $modes }.
    { $count ->
        [1] This weapon has only one way to strike.
       *[other] Press { $key } or click to switch.
    }
wg-melee-mode-hud-unbound = (unbound)
wg-melee-mode-examine = Attack mode: [color=yellow]{ $mode }[/color], { $description }{ $count ->
    [0] {""}
   *[other] {" "}Also: { $others }.
}

wg-melee-mode-slash = Slash
wg-melee-mode-slash-desc = draws the edge across in a wider arc; opens arteries and tendons.
wg-melee-mode-stab = Stab
wg-melee-mode-stab-desc = thrusts the point farther in a narrow line; pierces armour, finds organs, and is quick to throw.
wg-melee-mode-blunt = Strike
wg-melee-mode-blunt-desc = crushes and staggers; tires the target and rattles skulls and joints.
wg-melee-mode-sunder = Sunder
wg-melee-mode-sunder-desc = heavy blows hack at armour and guards with deep penetration and can't be deflected; light swings are unchanged.

ui-options-header-wg-melee = Melee combat
ui-options-function-wg-melee-guard = Guard (hold; tap to parry, during a windup to feint)
ui-options-function-wg-melee-dodge = Dodge (while moving)
ui-options-function-wg-melee-cycle-mode = Cycle attack mode

guide-entry-wg-melee-combat = Melee Combat

## Character creator

wg-body-rig-creator-button-none = Custom body...
wg-body-rig-creator-button-worn = Custom body (worn)...
wg-body-rig-creator-tooltip = Open the character studio. You can change the shape of your body there. The species still sets the voice, the diet and the biology.
wg-body-rig-creator-markings = Your character has a custom body. It shows only hair and facial hair. To show a different marking, open the custom body and use Add a species marking.

## A species' parts

wg-body-rig-default-name = My body

wg-body-rig-human-torso-m = Torso
wg-body-rig-human-head-m = Head
wg-body-rig-human-r-arm = Right arm
wg-body-rig-human-l-arm = Left arm
wg-body-rig-human-r-leg = Right leg
wg-body-rig-human-l-leg = Left leg
wg-body-rig-human-l-foot = Left foot
wg-body-rig-human-r-foot = Right foot
wg-body-rig-human-l-hand = Left hand
wg-body-rig-human-r-hand = Right hand
wg-body-rig-look-eyes = Eyes
wg-body-rig-look-other = Feature

## Errors

wg-body-rig-error-invalid = The body data is not correct.
wg-body-rig-error-canvas = The canvas must be 32x32 or 64x64 pixels.
wg-body-rig-error-frame = The frame must be inside the canvas.
wg-body-rig-error-parts = A body must have 1 to { $parts } parts.
wg-body-rig-error-loop = Parts cannot attach to each other in a loop.
wg-body-rig-error-torso = A body must have one torso.
wg-body-rig-error-torso-part = You cannot save a torso as a part. Save the full body.
wg-body-rig-error-head = A body can have only one head.
wg-body-rig-error-holders = A maximum of { $holders } parts can hold items.
wg-body-rig-error-segments = A maximum of { $segments } parts can be body segments.
wg-body-rig-error-movers = A maximum of { $movers } parts can support the body.
wg-body-rig-error-budget = The body costs too many points. A body can cost a maximum of { $budget } points.
wg-body-rig-error-mounts = The body has too many gear mounts for this server.
wg-body-rig-error-core = You can attach the torso and the head only to each other, to decorations, or to body segments. These body segments must not hold items or support the body.
wg-body-rig-error-crowded = Each side can have a maximum of { $limbs } arms, { $limbs } hands, { $limbs } legs and { $limbs } feet. A body can have a maximum of { $limbs } tails and body segments together.
wg-body-rig-error-mount = A part has a gear mount that is not available.
wg-body-rig-error-abilities = A decoration, the torso or the head cannot hold items or support the body.
wg-body-rig-error-anchor = An anchor is too far from its initial position.
wg-body-rig-error-blank = The part has no art.
wg-body-rig-error-small = In each facing, draw a minimum of { $pixels } pixels in the frame. Pixels with less than 50% opacity do not count.
wg-body-rig-error-small-core = In each facing, the body without its limbs must have a minimum of { $core } pixels in the frame.
wg-body-rig-error-small-frame = In each frame of the animation, each facing must have a minimum of { $pixels } pixels.
wg-body-rig-error-frames = The animation has too many frames for this server.
wg-body-rig-error-frames-off = Animations are off on this server. Remove the frames.
wg-body-rig-error-poses = The body has too many poses for this server.
wg-body-rig-error-poses-off = Poses are off on this server. Remove the poses.
wg-body-rig-error-total-frames = The walk and the poses together can have a maximum of { $frames } frames.
wg-body-rig-error-pose-name = Give each pose and each loop a different name.
wg-body-rig-error-loops = The body has too many loops for this server.
wg-body-rig-error-loops-off = Loops are off on this server. Remove the loops.
wg-body-rig-error-total-loop-frames = The loops together can have a maximum of { $frames } frames.
wg-body-rig-error-loop-sheets = The loops are too complex. Use fewer frames, or give the parts of each loop the same depth and order.
wg-body-rig-error-loop-torso = A loop cannot move the torso. Select a different part.
wg-body-rig-error-loop-nested = A part above or below this part has a loop. Use one loop for all these parts.
wg-body-rig-error-loop-clothing = A part that wears clothing cannot have a loop. In Clothing mode, set the part to Bare or Under. You can also set its depth to Behind or Front in all facings.
wg-body-rig-error-small-loop = In each facing, the body without its loops must have a minimum of { $pixels } pixels in the frame.
wg-body-rig-error-redrawn = The animations have too much new art. In all the frames together, you can redraw a maximum of { $redrawn } parts.
wg-body-rig-error-size = The body has too much art. Remove parts or frames, or use fewer colors.
wg-body-rig-error-missing = The saved body is not available.
wg-body-rig-error-full = Your library has no space for more bodies. Delete a body first.
wg-body-rig-error-full-parts = Your library has no space for more parts. Delete a part first.
wg-body-rig-error-blocked = An admin blocked this body.
wg-body-rig-error-daily = You cannot save more new bodies or parts today. Try again tomorrow, or replace a saved item.
wg-body-rig-error-unlisted = An admin removed this item from the shared library. You cannot share it.
wg-body-rig-error-banned = An admin does not let you share bodies and parts.
wg-body-rig-error-disabled = Custom bodies are off on this server.
wg-body-rig-error-cooldown = You did that too quickly. Wait, then try again.
wg-body-rig-error-failed = The server could not save the body. Try again.

## Admin

wg-body-rig-admin-remove = Remove custom body
wg-body-rig-admin-block = Block custom body

cmd-bodyrigblock-desc = Blocks a custom body by its hash and removes it from all characters, or removes the block.
cmd-bodyrigblock-help = Usage: { $command } <hash> [blocked: true/false]
cmd-bodyrigblock-invalid-args = Give a body hash from the admin log. You can also give true or false.
cmd-bodyrigblock-unknown = No body has that hash.
cmd-bodyrigblock-failed = The database did not accept the change. The cause is in the log.
cmd-bodyrigblock-blocked = Body blocked.
cmd-bodyrigblock-unblocked = Body unblocked.

cmd-bodyriglibrary-desc = Opens the admin library of custom bodies and parts. Use it to find and remove bad items.
cmd-bodyriglibrary-help = Usage: { $command }

## Admin library

wg-body-rig-admin-title = Custom bodies and parts
wg-body-rig-admin-parts = Parts
wg-body-rig-admin-bodies = Bodies
wg-body-rig-admin-filter-shared = Shared
wg-body-rig-admin-filter-saved = In any library
wg-body-rig-admin-filter-unlisted = Removed
wg-body-rig-admin-filter-blocked = Blocked
wg-body-rig-admin-search = Search names, players and hashes
wg-body-rig-admin-newer = Newer
wg-body-rig-admin-older = Older
wg-body-rig-admin-refresh = Refresh
wg-body-rig-admin-loading = Loading...
wg-body-rig-admin-none = No items found.
wg-body-rig-admin-page = Page { $page } (newest first)
wg-body-rig-admin-error = The command failed. Refresh the list and try again. The cause is in the server log.
wg-body-rig-admin-pick = Select an item on the left to see its data.
wg-body-rig-admin-unnamed = (in no library)
wg-body-rig-admin-by = By { $player }, { $time } UTC
wg-body-rig-admin-by-banned = By { $player } (cannot share), { $time } UTC
wg-body-rig-admin-use = In { $kept ->
    [one] { $kept } library
   *[other] { $kept } libraries
}, worn by { $worn ->
    [one] { $worn } saved character
   *[other] { $worn } saved characters
}
wg-body-rig-admin-state-shared = shared
wg-body-rig-admin-state-unlisted = removed
wg-body-rig-admin-state-blocked = blocked
wg-body-rig-admin-unlist = Remove from shared
wg-body-rig-admin-unlist-tooltip = Removes the item and all its copies from the shared library. Players cannot share it again. They keep the copies that they have.
wg-body-rig-admin-list = Let owners share
wg-body-rig-admin-list-tooltip = Lets the owners of this item share it again.
wg-body-rig-admin-block-art = Block
wg-body-rig-admin-block-art-tooltip = Removes the item from all characters. Players cannot use it again. Other bodies can also contain a blocked part. Block those bodies separately.
wg-body-rig-admin-unblock-art = Unblock
wg-body-rig-admin-unblock-art-tooltip = Lets players save and wear the item again.
wg-body-rig-admin-ban = Stop player from sharing
wg-body-rig-admin-ban-tooltip = Removes all the items of { $player } from the shared library. { $player } cannot share more items. Players keep the copies that they have.
wg-body-rig-admin-unban = Let player share
wg-body-rig-admin-unban-tooltip = Lets { $player } share bodies and parts again.
wg-body-rig-admin-sure = Confirm?
wg-body-rig-admin-missing = The art is missing or is damaged.
wg-body-rig-admin-whole = Full body
wg-body-rig-admin-walk = Walk
wg-body-rig-admin-frame = { $animation }, frame { $number }
wg-body-rig-admin-frame-part = { $name }, redrawn in { $animation }, frame { $number }
wg-body-rig-admin-part-name = { $name } ({ $kind })

wg-body-rig-surgery-misfit = This limb does not fit on the patient.
wg-body-rig-surgery-misfit-missing = This limb does not fit. The patient needs: { $limbs }.
wg-body-rig-surgery-missing = { $surgery }: { $limbs }
wg-body-rig-limb = { $name } ({ $kind })
wg-body-rig-limb-kind = { $side ->
    [left] left { $kind ->
        [arm] arm
        [hand] hand
        [leg] leg
       *[foot] foot
    }
    [right] right { $kind ->
        [arm] arm
        [hand] hand
        [leg] leg
       *[foot] foot
    }
   *[none] { $kind ->
        [tail] tail
       *[segment] body segment
    }
}
surgery-popup-step-WGSurgeryStepReattachLimb = {$user} attaches a limb to {$target}'s {$part}.
surgery-popup-step-WGSurgeryStepSealLimb = {$user} seals the wounds on {$target}'s {$part}.

wg-body-rig-spawn-wait = The server did not load your custom body yet. You will join the round when the body is ready.
wg-body-rig-slot-closed = This body has no part that can wear that.

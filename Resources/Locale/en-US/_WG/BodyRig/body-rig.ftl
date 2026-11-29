## Character creator

wg-body-rig-creator-button-none = Custom body...
wg-body-rig-creator-button-worn = Custom body (worn)...
wg-body-rig-creator-tooltip = Open the character studio on your character's body, to redraw it in any shape. The species still decides voice, diet and biology.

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

wg-body-rig-error-invalid = The body is malformed.
wg-body-rig-error-canvas = The canvas must be 32 or 64 pixels square.
wg-body-rig-error-frame = The frame must lie inside the canvas.
wg-body-rig-error-parts = A body needs at least one part, and at most 24.
wg-body-rig-error-loop = Parts can't be attached to each other in a loop.
wg-body-rig-error-torso = A body needs exactly one torso.
wg-body-rig-error-torso-part = A torso can't be kept as a part. Save the body instead.
wg-body-rig-error-head = A body can have at most one head.
wg-body-rig-error-holders = At most 4 parts of a body can hold items.
wg-body-rig-error-segments = At most 4 parts of a body can be segments.
wg-body-rig-error-movers = At most 4 parts of a body can carry it.
wg-body-rig-error-mounts = A body has more gear mounts than this server allows.
wg-body-rig-error-mount = A part has a gear mount that no longer exists.
wg-body-rig-error-abilities = Decoration, the torso and the head can't hold items or carry the body.
wg-body-rig-error-anchor = An anchor is further away than the canvas is wide.
wg-body-rig-error-blank = Nothing is drawn on the part yet.
wg-body-rig-error-small = Every facing must show at least 60 pixels inside the frame.
wg-body-rig-error-missing = That saved body no longer exists.
wg-body-rig-error-full = Your saved bodies are full. Delete one first.
wg-body-rig-error-full-parts = Your saved parts are full. Delete one first.
wg-body-rig-error-blocked = That body has been blocked by an admin.
wg-body-rig-error-daily = You've saved too many new bodies and parts today. Try again tomorrow, or save over one you have.
wg-body-rig-error-unlisted = An admin took that out of the shared library, so it can't be shared.
wg-body-rig-error-banned = An admin stopped you from sharing bodies and parts.
wg-body-rig-error-disabled = Custom bodies are turned off on this server.
wg-body-rig-error-cooldown = Wait a moment before saving again.
wg-body-rig-error-failed = The body couldn't be saved.

## Admin

wg-body-rig-admin-remove = Remove custom body
wg-body-rig-admin-block = Block custom body

cmd-bodyrigblock-desc = Blocks a custom body by hash, taking it off every character and refusing it from now on, or lifts a block.
cmd-bodyrigblock-help = Usage: { $command } <hash> [blocked: true/false]
cmd-bodyrigblock-invalid-args = Expected a body hash from the admin log, and optionally true or false.
cmd-bodyrigblock-unknown = No body has that hash.
cmd-bodyrigblock-blocked = Body blocked.
cmd-bodyrigblock-unblocked = Body unblocked.

cmd-bodyriglibrary-desc = Opens the admin library of custom bodies and parts, to look through them and take bad ones out.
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
wg-body-rig-admin-none = Nothing here.
wg-body-rig-admin-page = Page { $page }, newest first
wg-body-rig-admin-error = That didn't work. Refresh and try again; the server log says why.
wg-body-rig-admin-pick = Pick one on the left to see all of it.
wg-body-rig-admin-unnamed = (in no library)
wg-body-rig-admin-by = by { $player }, { $time } UTC
wg-body-rig-admin-by-banned = by { $player } (can't share), { $time } UTC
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
wg-body-rig-admin-unlist-tooltip = Takes it out of the shared library, every copy of it too, and lets nobody share it again. Those who have it keep it.
wg-body-rig-admin-list = Allow sharing
wg-body-rig-admin-list-tooltip = Lets its owners share it again.
wg-body-rig-admin-block-art = Block
wg-body-rig-admin-block-art-tooltip = Takes it off every character and refuses it from now on. Bodies that a part was added to are other bodies, and stay: block those too.
wg-body-rig-admin-unblock-art = Unblock
wg-body-rig-admin-unblock-art-tooltip = Lets players save and wear it again.
wg-body-rig-admin-ban = Stop player sharing
wg-body-rig-admin-ban-tooltip = Takes all { $player } shares out of the shared library and lets them share nothing more. They keep their bodies and parts.
wg-body-rig-admin-unban = Let player share
wg-body-rig-admin-unban-tooltip = Lets { $player } share bodies and parts again.
wg-body-rig-admin-sure = Are you sure?
wg-body-rig-admin-missing = Its art is gone or can't be read.
wg-body-rig-admin-whole = All of it
wg-body-rig-admin-part-name = { $name } ({ $kind })

wg-body-rig-surgery-misfit = That limb goes nowhere on them.
surgery-popup-step-WGSurgeryStepReattachLimb = {$user} is attaching a limb onto {$target}'s {$part}!
surgery-popup-step-WGSurgeryStepSealLimb = {$user} is sealing the wounds on {$target}'s {$part}.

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

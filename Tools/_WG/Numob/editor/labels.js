// How the editor words each HTN node on its cards. A condition is a clause read after "if", an action an order.
//
// {field} puts the field's value in (a key as its chip), {field%} a share as a percent, and {field?yes|no} picks a
// wording by whether the field is set (true, non-zero, non-empty); both sides may hold more fields. A condition with
// an invert field gives [met, inverted]. Fields a wording uses leave the card's field list. A node not listed here
// shows its type name.
export const LABELS = {
  // ---------- conditions ----------
  ActiveHandComponentPrecondition: ["it holds {components}", "it doesn't hold {components}"],
  ActiveHandFreePrecondition: "it has a free hand",
  BuckledPrecondition: "{isBuckled?it is buckled|it isn't buckled}",
  CoordinatesNotInRangePrecondition: "{targetKey} is farther than {rangeKey}",
  InContainerPrecondition: "{isInContainer?it is in a container|it isn't in a container}",
  KeyEqualsPrecondition: "{key} is {value}",
  KeyExistsPrecondition: "{key} is set",
  MobAdvanceAllowedPrecondition: "it may advance",
  MobChancePrecondition: "a {chance%} roll passes",
  MobCommandPrecondition: "its command is {kinds}",
  MobCooldownPrecondition: "cooldown {key} is over",
  MobDormantPrecondition: "{returning?it is heading home to go dormant|it is dormant}",
  MobFireBlockedPrecondition: "its shot has been blocked too long",
  MobGunReadyPrecondition: ["it holds a gun with rounds", "it holds no gun with rounds"],
  MobHasComponentPrecondition: ["it has {components}", "it lacks {components}"],
  MobHasGunPrecondition: ["it has a gun", "it has no gun"],
  MobHasSlotPrecondition: ["it isn't held back for an attack slot", "it is held back for an attack slot"],
  MobHoldingPrecondition: ["it holds {key?{key}|a {whitelist}}", "it doesn't hold {key?{key}|a {whitelist}}"],
  MobHauntPrecondition: "it has seen no hostile for its calm time",
  MobHostileClosePrecondition: ["a hostile is inside its keep distance", "no hostile is inside its keep distance"],
  MobHostilePointBlankPrecondition: "a seen hostile is inside its stand distance and its gun has rounds",
  MobHurtPrecondition: ["it is hurt past {above%} of down", "it is hurt less than {above%} of down"],
  MobInContactPrecondition: ["{sensedOnly?it senses a hostile|it has a hostile or a recent threat}", "{sensedOnly?it senses no hostile|it has no hostile or recent threat}"],
  MobInHazardPrecondition: "{burningOnSafe?it is burning on a safe tile|it is in a hazard or was just hurt by one}",
  MobLurkPrecondition: "it is lurking out of its hostile's sight",
  MobMeleeAllowedPrecondition: "it may melee",
  MobMoralePrecondition: ["morale is {state}{orWorse? or worse}", "morale isn't {state}{orWorse? or worse}"],
  MobNeedsCoverPrecondition: "it should take cover",
  MobOnGuardPrecondition: "it is still on guard",
  MobOrderPrecondition: "its order is {kind}",
  MobPackPrecondition: "its pack is shadowing the hostile",
  MobRefillPrecondition: "its gun is empty with no spare, and an ammo box fits",
  MobReloadPrecondition: "{dry?its gun is dry|it can reload or ready its gun}{stow? and a bag takes the gun}",
  MobSearchPrecondition: "{role?it holds the {role} role in a search|it has a search{pending? or a pending alert}}",
  MobSquadRolePrecondition: "its squad role is {role}",
  MobTargetHiddenPrecondition: "the hostile {maxHidden?has been hidden {minHidden}–{maxHidden} s|{minHidden?has been hidden over {minHidden} s|is hidden}}{minDistance?, {minDistance}+ tiles from where it was seen}",
  MobTargetVisiblePrecondition: ["it sees a hostile{clearShot? with a clear shot}", "it sees no hostile{clearShot? with a clear shot}"],
  MobThreatWeaponPrecondition: ["the hostile holds a {weapon}", "the hostile holds no {weapon}"],
  MobThrowReadyPrecondition: "it may throw at its hostile",
  MobUnarmedPrecondition: "{gun?it has lost its gun|it has no usable weapon}",
  MobUnderFirePrecondition: ["it is under fire", "it isn't under fire"],
  MobUnreachableHostilePrecondition: "it can't reach its hostile",
  MobWaitingPrecondition: "it is holding back for an ally",
  MobWaryPrecondition: "its wary state is {states}",
  PulledPrecondition: "{isPulled?it is being pulled|it isn't being pulled}",
  TargetInRangePrecondition: "{targetKey} is within {rangeKey}",
  TargetReachablePrecondition: "it can reach {targetKey}{allowLineOfSight? or sees it}",
  TraderDevourPrecondition: "the body it is going for is at {stages}",
  TraderFleePrecondition: "its getting away is at {stages}",
  WGCavernRaiderPrecondition: "the raider is at {stages}",
  WGCavernSurveyorPrecondition: "the surveyor is at {stages}",
  WGCrewAtStationsPrecondition: "its ship is at battle stations",
  WGCrewBartenderPrecondition: "the order it is working is at {stages}",
  WGCrewBreakDuePrecondition: "a break is due and it has nothing better to do",
  WGCrewChefPrecondition: "the dish it is cooking is at {stages}",
  WGCrewGrabPrecondition: "the one it is taking alive is {states}",
  WGCrewLoadedGunPrecondition: "it has a loaded gun",
  WGCrewMayFightPrecondition: "its engagement rule lets it fight",
  WGCrewMedicPrecondition: "what its patient needs now is {stages}",
  WGCrewOnBreakPrecondition: "it is on a break",
  WGCrewWorkPrecondition: "its job is at {stages}",
  WGIntentPrecondition: "its engagement is at {phases}",
  WGRemadeOrderPrecondition: "the Director has it on {orders}",
  WGTrappedMinerPrecondition: "the miner is at {stages}",

  // ---------- actions ----------
  DropOperator: "Drop what it holds",
  GunOperator: "Shoot {targetKey}",
  InteractWithOperator: "Interact with {targetKey}",
  JukeOperator: "Juke ({jukeType})",
  MeleeFootworkOperator: "Use melee footwork",
  MeleeOperator: "Melee {targetKey}",
  MobClaimAdvanceOperator: "Claim an advance place",
  MobConsumeOperator: "Eat or drink {key}",
  MobFaceAlertOperator: "Face the hostile, or else the alert",
  MobFaceGlanceOperator: "Face the point it glances at",
  MobFaceGuardOperator: "Face where the hostile was last seen{step?, within {step}°}",
  MobFaceSafeOperator: "Face the danger it fled{cornered?, cornered}",
  MobFaceSearchOriginOperator: "Face the search origin",
  MobFaceWaryOperator: "Face the threat it watches",
  MobFindAmmoOperator: "Find ammo for its gun",
  MobFindEntityOperator: "Find the nearest {whitelist}{claim? nobody else is after}",
  MobFindHeldOperator: "Find the {whitelist} it holds",
  MobFindItemOperator: "Find a matching item{allowGround?| it carries}",
  MobFindRefillOperator: "Find an ammo box to refill from",
  MobFindSeatOperator: "Find a free seat",
  MobFindVendorOperator: "Find a machine that sells a {sells}",
  MobFireMoveOperator: "Move to {targetKey}, firing on the way",
  MobInjectSelfOperator: "Inject itself with {key}",
  MobJoinSearchOperator: "Turn its alert into a search",
  MobPickAdvanceOperator: "Pick a path to the hostile",
  MobPickApproachOperator: "Pick a tile closer to the threat",
  MobPickBoltOperator: "Pick a path away from the threat",
  MobPickClearPointOperator: "Pick a tile with a clear shot",
  MobPickCommandPointOperator: "Pick where its command sends it",
  MobPickCoverOperator: "Pick a tile hidden from the threat",
  MobPickEscapeOperator: "Pick the nearest safe tile",
  MobPickFirePointOperator: "Pick a firing tile in its squad's line",
  MobPickFlankOperator: "Pick a flanking tile",
  MobPickHauntOperator: "Pick a spot to haunt",
  MobPickHomeOperator: "Pick the way back inside its leash",
  MobPickInvestigateOperator: "Pick the alert to investigate",
  MobPickLurkOperator: "Pick a spot out of the target's sight",
  MobPickPatrolOperator: "Pick a patrol to the least visited area",
  MobPickRegroupOperator: "Pick the nearest ally to regroup on",
  MobPickReturnOperator: "Pick the way home to go dormant",
  MobPickSearchOperator: "Pick the next tile to search",
  MobPickShadowOperator: "Pick a path towards its pack slot",
  MobPickTargetOperator: "Target the hostile it senses, into {key}",
  MobPickWaitPointOperator: "Pick a hidden tile to wait at",
  MobPickWanderOperator: "Pick a wander path",
  MobPickUpOperator: "Pick up {key}",
  MobRefillOperator: "Refill the magazine from {key}",
  MobReloadOperator: "Reload with {key}",
  MobResistFireOperator: "Stop, drop and roll",
  MobShadowOperator: "Shadow the pack's target for {time} s",
  MobSitOperator: "Sit down in {key}",
  MobStandFireOperator: "Fire in place at {targetKey}, up to {timeout} s",
  MobStartCooldownOperator: "Start cooldown {key}: {min}–{max} s",
  MobStowGunOperator: "Stow its gun in a bag",
  MobSuppressOperator: "{blocked?Fire through the grille or glass at the hostile|{visible?Suppress the hostile, or where it was last seen|Suppress where the hostile was last seen}}{order?, while ordered| for {key}}",
  MobTakeItemOperator: "Take {key} in hand",
  MobUseOnOperator: "Use {key}{anyHeld? or whatever it holds} on {targetKey}",
  MobTakeSlotOperator: "Take an attack slot",
  MobThrowItemOperator: "Throw {key} at the hostile{prime?, primed}",
  MobUseInHandOperator: "Use {key} in hand",
  MobVendOperator: "Buy {itemKey} from {targetKey}",
  MobWaitOperator: "Wait {min}–{max} s",
  MobWaitSlotOperator: "Wait up to {time} s for an attack slot",
  MoveToOperator: "Move to {targetKey} within {rangeKey}",
  NoOperator: "Do nothing",
  RandomOperator: "Set {targetKey} to a random {minKey}–{maxKey}",
  RotateToTargetOperator: "Turn to {targetKey}",
  SetRandomFloatOperator: "Set {targetKey} to a random {minAmount}–{maxAmount}",
  TraderDevourEatOperator: "Swallow the body it stands over",
  TraderPickFleeGoalOperator: "Pick the safe tile farthest from whoever hurt it",
  TraderPickMealGoalOperator: "Pick the way to the body",
  UnPullOperator: "Break free of a pull",
  UnbuckleOperator: "Unbuckle",
  UtilityOperator: "Pick the best {proto} into {key}",
  WaitOperator: "Wait for {key}",
  WGCavernPickRaiderGoalOperator: "Pick the spot it runs to, away from whoever hurt it",
  WGCavernPickSurveyorGoalOperator: "Pick the spot it walks off to",
  WGCavernSurveyorLeaderOperator: "Take whoever leads it out as the one to follow",
  WGCleanTileOperator: "Clean the tile at {targetKey}",
  WGCrewBartenderCollectOperator: "Take the empty glass back to the rack",
  WGCrewBartenderMixOperator: "Take a glass and pour what this dispenser has for the drink",
  WGCrewBartenderServeOperator: "Set the drink on the counter, or hand it over",
  WGCrewBraceOperator: "Brace, covering the hostile's approach",
  WGCrewChefCollectOperator: "Pick the cooked dish up",
  WGCrewChefCookOperator: "Stand by the appliance until it is done",
  WGCrewChefFetchOperator: "Take the next ingredient from the stores",
  WGCrewChefLoadOperator: "Load the appliance, and start it once everything is in",
  WGCrewChefServeOperator: "Put the dish on the counter",
  WGCrewEndBreakOperator: "End the break",
  WGCrewFallBackOperator: "Pick cover to fall back to",
  WGCrewFindKitOperator: "Find a piece of its own kit it has lost",
  WGCrewGrabCuffOperator: "Cuff them while they are down",
  WGCrewGrabStandDownOperator: "Stand down",
  WGCrewGrabStrapOperator: "Strap them into the chair",
  WGCrewGrabSwingOperator: "Swing its baton until they go down",
  WGCrewGrabTowOperator: "Take them in tow",
  WGCrewGrenadeOperator: "Throw a grenade round the hostile's corner",
  WGCrewMedicAttendPodOperator: "Attend the autodoc its patient is in",
  WGCrewMedicOperateOperator: "Operate on the patient on its table",
  WGCrewMedicPutDownOperator: "Put the patient it carries into the bed, drawer, pod or table",
  WGCrewMedicTakeHoldOperator: "Take hold of the patient again",
  WGCrewMedicTakeInOperator: "Pick a free bed or drawer and pick the patient up",
  WGCrewMedicToPodOperator: "Take the bed patient to a free autodoc",
  WGCrewMedicToTableOperator: "Take the bed patient to a free operating table",
  WGCrewMedicTreatOperator: "Treat the patient where they lie, most urgent first",
  WGCrewMusterOperator: "Muster in the hold",
  WGCrewPatchOperator: "Patch itself up in cover",
  WGCrewPestOperator: "Pick a pest to hunt",
  WGCrewPickBartenderGoalOperator: "Pick where this step of the order is done",
  WGCrewPickChefGoalOperator: "Pick where this step of the dish is done",
  WGCrewPickGrabGoalOperator: "Pick the way to {chair?the chair|the one it is taking alive}",
  WGCrewPickMedicGoalOperator: "Pick the way to its patient, or to where it is carrying them",
  WGCrewPickWorkGoalOperator: "Pick where this step of the job is done",
  WGCrewReturnOperator: "Return to its ship",
  WGCrewSidestepOperator: "Sidestep while shooting",
  WGCrewStartBreakOperator: "Go on a break",
  WGCrewStationsOperator: "Go to battle stations",
  WGCrewTargetOperator: "Pick a hostile aboard",
  WGCrewWearOperator: "Put {key} back on",
  WGCrewWorkFeedOperator: "Feed the machine its fuel and switch it on",
  WGCrewWorkFetchToolOperator: "Pick its repair tool back up",
  WGCrewWorkMendOperator: "Work its tool on the damaged thing until it is whole",
  WGCrewWorkRebuildOperator: "Rebuild the missing piece with its SRD",
  WGCrewWorkTakeOperator: "Pick the cargo up",
  WGCrewWorkUnloadOperator: "Put the cargo down at home",
  WGDrawWeaponOperator: "Draw its best weapon",
  WGHolsterWeaponOperator: "Holster its weapon",
  WGIntentCoverOperator: "Stand with its weapon on them until they answer",
  WGIntentPickGoalOperator: "Pick the way to the one it downed, or the way off",
  WGIntentTakeOperator: "Take what its endpoint calls for from the downed",
  WGIntentWalkedOffOperator: "End its walk off, wherever it got",
  WGPickDirtyTileOperator: "Pick a dirty tile within {range}",
  WGPickGunneryOperator: "Pick a gun console{seat?, seated}",
  WGPickHelmOperator: "Pick {anyHelm?any helm|its helm}{seat?, seated}",
  WGPickTrappedMinerGoalOperator: "Pick the spot it walks off to",
  WGReloadOperator: "Reload its weapon",
  WGRemadeEnterVentOperator: "Wait until nobody is looking, then go into the vent",
  WGRemadePickGoalOperator: "Pick the place the Director pointed it at into {key}",
  WGRemadeRaiseGrowthOperator: "Stop and work until the growth stands",
  WGRemadeStashCorpseOperator: "Let go of the corpse and go into the vent with it",
  WGRemadeTakeCorpseOperator: "Take hold of the corpse",
  WGTakeGunneryOperator: "Man the gun console",
  WGTakeHelmOperator: "Take the helm",
};

/** Parses a wording into text and { field, pct, yes, no } parts. */
export function parse(text) {
  let i = 0;
  const read = (stops) => {
    const out = [];
    let plain = "";
    while (i < text.length && !stops.includes(text[i])) {
      if (text[i] !== "{") {
        plain += text[i++];
        continue;
      }
      if (plain) out.push(plain);
      plain = "";
      i++;
      const name = /^\w+/.exec(text.slice(i))[0];
      i += name.length;
      const part = { field: name, pct: text[i] === "%" };
      if (part.pct) i++;
      if (text[i] === "?") {
        i++;
        part.yes = read("|}");
        part.no = [];
        if (text[i] === "|") {
          i++;
          part.no = read("}");
        }
      }
      i++; // the closing brace
      out.push(part);
    }
    if (plain) out.push(plain);
    return out;
  };
  return read("");
}

/** Wordings that name a node or field the schema doesn't have, as messages. */
export function checkLabels(schema) {
  const problems = [];
  const fields = (parts) => parts.flatMap((p) => (typeof p === "string" ? [] : [p.field, ...fields(p.yes || []), ...fields(p.no || [])]));
  for (const [type, label] of Object.entries(LABELS)) {
    const spec = schema.nodes[type];
    if (!spec) {
      problems.push(`labels.js words ${type}, which no longer exists`);
      continue;
    }
    for (const text of [label].flat()) {
      for (const field of fields(parse(text))) {
        if (!spec.fields.some((f) => f.name === field)) problems.push(`labels.js: ${type} has no field ${field}`);
      }
    }
  }
  return problems;
}

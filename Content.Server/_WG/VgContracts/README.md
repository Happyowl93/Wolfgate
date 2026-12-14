# VgContracts

V.NET Contracts is the PDA app that hires the Viper Group. A client posts the work and names a price. A Viper signs it,
does it and is paid. The money goes from the client's bank straight to the Viper who signed, untaxed.

## Getting the app

The app is in the PDA's App Store under Utility, and any PDA can download it. A character who joins in a Viper Group job
already has it. So does a Viper cyborg.

## Posting a contract

Any character can post, whatever their company. The app has two tabs, the client's own contracts and the form for a new
one. The form asks for the kind of work, the targets, a price and how the price is paid. There are four kinds:

- **Cull.** People to kill.
- **Hull.** Ships to wreck.
- **Extraction.** People to bring alive to Caelestinus Central. This is a rescue. A client may list themselves.
- **Other work.** Anything else.

A cull, a hull or an extraction lists one to six targets. A target is picked from a list, and typing in the list's box
finds a name faster. The list of people has every character who holds a job this round, whatever their company. The list
of ships has every player ship with a deed or a hull number that shows its name on radar. A cull cannot name the client,
a new player or someone already dead.

The price is for the whole contract, from 1,000 to 5,000,000 thalers. It is paid in one of three ways:

- **All before.** The whole price moves when a Viper signs.
- **Half and half.** Half moves at the signing and half as the work is done. Of an odd price the larger half moves
  first, so 1,001 thalers pays 501 at the signing.
- **All when done.** Nothing moves at the signing.

The part paid for the work is split evenly over the targets, and each share moves when its target is done. Other work
pays that part when the signer reports the job done and the client confirms it.

Posting costs nothing. A post is refused if the client's bank could not cover the part paid at the signing, if the
client is marked a betrayer, or if the client already has three contracts that are not closed.

## Before and after the signing

While nobody has signed, any Viper may answer with the Group's own price. The client agrees, and it becomes the price.
The client may also withdraw the contract.

Once a Viper signs, the targets, the price and the pay mode are fixed. The client cannot call off a signed cull, hull or
extraction. Other work can be cancelled at any time. Money already paid stays with the Vipers, and a cancel after the
job was reported done leaves the rest owed. A cancel, a drop, a mark and a pardon cannot be taken back, so each asks for
a second press.

## When a target counts

- **Cull.** The target dies. How is not asked, so a death by another hand or by accident counts the same. The contract
  is on the body the target had at the signing, and a body they are given later is free of it. A target who goes into
  cryo sleep and does not come back before the sleep runs out leaves the list, and their share is never owed.
- **Hull.** The ship is destroyed or left a wreck. Destroyed means the ship ceases to exist by any
  road but a sale. A drydock breaking it up, a warhead taking the hull, and the game cleaning it up as abandoned all
  count. A ship that is only shot full of holes still exists. Wrecked means it has lain undocked with a dark helm for
  two hours. Its helm must have had power at some point since the signing, and time in dock is not counted. A ship
  that is sold leaves the list at the sale, and its share is never owed.
- **Extraction.** The target is alive on Caelestinus Central, having been away from it at some point since the signing.
  Who brought them is not asked, and a target who walks in alone counts. A ship docked at Central is not Central. A
  target brought in dead counts once revived there.

A contract closes when every target is done or off the list and nothing is owed.

## Owing money

A share that cannot move when it falls due is owed. That happens when the client's bank is short, the client is not
connected, or the server has bank deposits switched off. The client pays the debt from the contract's page. Any Viper
may also collect it. Collected money goes to the signer, not to the Viper who collected.

A Viper may mark a client who leaves finished work unpaid as a contract betrayer. The mark can be made five minutes
after money fell due, five minutes after other work was reported done and not confirmed, or at once if the client
cancelled after the report. The betrayer and the debt are called on the Vipers' radio channel and listed on their
betrayers page, and the client can post nothing more. Paying the debt lifts the mark. So does a Viper's pardon, which
strikes the debt.

## Who sees a contract

Only the client and the Vipers see a contract. A cull that names a Viper is hidden from that Viper. The app shows the
contracts of whoever carries the PDA, so a PDA that changes hands shows its new carrier their own. Each contract has a
thread where the client and the Vipers write to each other, 200 characters to a line. The PDA gives a notice when a
contract moves: a quote, a signing, a target done, money paid or owed, a new line in the thread. Nothing is hidden from
admins, who have every step and every line in their log.

## Working as a Viper

A Viper's app has two more tabs, the board and the betrayers. The board shows what waits for a signature and what is in
work.

- **Sign.** Any Viper may sign any open contract but their own. The part paid before moves at once, or the signing is
  refused. It is also refused if a cull's targets are all dead already, a hull contract's ships have all left the
  sector, or an extraction's targets all stand on Central already.
- **Drop.** The signer may give a contract up. They pay back the part paid before for every target not done, and a drop
  they cannot repay is refused. With nothing done the contract goes back on the board. Otherwise the targets left come
  off the list, and the contract closes once nothing is owed.
- **Collect, mark, pardon.** These are open to any Viper, not only the signer.

Work pays the signer, whoever did it. With the signer out of the round it pays the highest-ranked Viper who is in it. A
contract is the reason for a fight and not a licence for one. The server's rules on escalation still hold.

## New players

A player who carries the newbie tag cannot be named on a cull, at the posting or at the signing. Their ship cannot be
named on a hull contract. They post only contracts paid in full before the work, so they can never owe the Vipers and be
marked. An extraction is open to them and for them.

## For developers and admins

An admin lists the round's contracts with `vgcontractlist`, and the admin log has every post, signing, payment,
completion, thread line and mark. Entry points:

- `WGVgContractSystem` is the book and every operation on it. Its `.Objectives.cs` decides the three automatic kinds.
- `WGVgContract.cs` has the records, the components and the admin command. The mark is `WGVgBetrayerComponent`.
- `WGVgContractRules` has the limits and the share arithmetic (`Share`), shared with the client.
- `VgContractsUi.cs` is the client: `VgContractsFragment`, its pages and `WGVgContractsBookSystem`.
- The store entry is `pdaApp` `VgContracts` and the cartridge is `WGVgContractsCartridge`. A job whose `assignedCompany`
  is `TheViperGroup` gets it at spawn. A Viper is any played body whose `CompanyComponent` names the Group.

Worth knowing before a change:

- The book reaches a PDA's carrier by `WGVgContractsBookEvent` (`Push`). The engine sends a PDA's screen state to every
  client with the PDA in view, so that state stays an empty `WGVgContractsUiState`.
- `Transfer` changes both bank accounts or neither. Money that cannot move goes on a contract's `Due`. The statuses are
  `Open`, `Active`, `Awaiting`, `Owed` and `Closed`.
- `Listed` says which ships can be named. The server checks a post name by name, whether the form's list showed the name
  or not.
- A dark helm is read from the game's own `ShipActivityComponent`, which it refreshes once a minute on a ship that
  carries `VesselComponent`. A ship without one can be destroyed but is never a wreck.

<!-- WOLFGATE-GENERATED START -->
<!-- Generated by python Tools/_WG/Ci/modules.py --write. Don't edit by hand. -->

## Files

### Server

- [`Content.Server/_WG/VgContracts/WGVgContract.cs`](WGVgContract.cs)
- [`Content.Server/_WG/VgContracts/WGVgContractSystem.cs`](WGVgContractSystem.cs)
- [`Content.Server/_WG/VgContracts/WGVgContractSystem.Objectives.cs`](WGVgContractSystem.Objectives.cs)

### Shared

- [`Content.Shared/_WG/VgContracts/WGVgContractUi.cs`](../../../Content.Shared/_WG/VgContracts/WGVgContractUi.cs)

### Client

- [`Content.Client/_WG/VgContracts/VgContractsControls.cs`](../../../Content.Client/_WG/VgContracts/VgContractsControls.cs)
- [`Content.Client/_WG/VgContracts/VgContractsUi.cs`](../../../Content.Client/_WG/VgContracts/VgContractsUi.cs)

### Integration tests

- [`Content.IntegrationTests/Tests/_WG/VgContracts/WGVgContractTest.cs`](../../../Content.IntegrationTests/Tests/_WG/VgContracts/WGVgContractTest.cs)

### Unit tests

- [`Content.Tests/_WG/VgContracts/WGVgContractRulesTest.cs`](../../../Content.Tests/_WG/VgContracts/WGVgContractRulesTest.cs)

### Prototypes

- [`Resources/Prototypes/_WG/VgContracts/cartridge.yml`](../../../Resources/Prototypes/_WG/VgContracts/cartridge.yml)

### Localization

- [`Resources/Locale/en-US/_WG/VgContracts/vg-contracts.ftl`](../../../Resources/Locale/en-US/_WG/VgContracts/vg-contracts.ftl)

## Non-modular edits

None.

<!-- WOLFGATE-GENERATED END -->

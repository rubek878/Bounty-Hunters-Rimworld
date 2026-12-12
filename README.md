# Bounty Hologram (RimWorld 1.7)

A buildable hologram that lists bounty contracts, with rival bounty hunters you can befriend, hire, team up with, or make enemies of.

## Features
- 18 contract types, 5 difficulty levels, premium (HIGH PAY) and urgent contracts
- Hunter roster with tiers, reputation, resentment, feuds, proteges and heirs
- Reserved contracts: ask to join or take them anyway
- Filters, sorting, ACTIVE and HISTORY tabs
- Mod options for offer limit, refresh speed, hunter death rate and payout

## Contract types
Kill, Capture, Hunt, Retrieve, Sabotage, Hack (needs Odyssey), Raze, Rescue, Cull, Demolish, Duel, Ambush, Defend, Escort, Assassinate, Hostage swap, Reinforce and Prison break.

## Install
Copy the `BountyHologram` folder into `RimWorld/Mods`, or subscribe on the Steam Workshop. Build the "Bounty hologram" (Misc tab, needs power).

## Compatibility
RimWorld 1.7. No hard dependencies. Optional: Hospitality, Odyssey (hack terminal missions), Biotech. Safe to add to an existing save.

## Building from source
`cd Source && dotnet build -c Release` (the project expects `Assembly-CSharp.dll` and the Unity assemblies, see `BountyHologram.csproj`). Output goes to `1.7/Assemblies`.

## Steam Workshop
https://steamcommunity.com/sharedfiles/filedetails/?id=3854543837

## License
MIT, see `LICENSE`.

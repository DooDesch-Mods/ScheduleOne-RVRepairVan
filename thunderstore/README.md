# RVRepairVan - Get Your RV Back on the Road

> 🛟 **Need help or found a bug?** Get support at [support.doodesch.de/rvrepairvan](https://support.doodesch.de/rvrepairvan).

> 🕕 **Updates on Thunderstore:** To avoid flooding Thunderstore with small releases, I upload there at most once a day, so it can be a bit behind. If you want the newest version right away, get it from [Nexus Mods](https://www.nexusmods.com/schedule1/mods/280) or [GitHub](https://github.com/DooDesch-Mods/ScheduleOne-RVRepairVan/releases/latest).

📖 **API documentation:** [docs.doodesch.de/mods/rvrepairvan/api/](https://docs.doodesch.de/mods/rvrepairvan/api/)

> ⚠️ **A required mod is missing on Thunderstore?** Thunderstore sometimes takes one of my library mods off its listing, and then r2modman and Gale can't install it. Get it from Nexus Mods or GitHub instead and put the DLL into the `Mods` folder of your profile. Stuck? Ask in the [Discord](https://mods.doodesch.de).
>
> - **Chassis:** [Nexus Mods](https://www.nexusmods.com/schedule1/mods/2918) · [GitHub](https://github.com/DooDesch-Mods/ScheduleOne-Chassis/releases/latest)
> - **MarcosBodyshop:** [Nexus Mods](https://www.nexusmods.com/schedule1/mods/2987) · [GitHub](https://github.com/DooDesch-Mods/ScheduleOne-MarcosBodyshop/releases/latest)
> - **Sideload:** [Nexus Mods](https://www.nexusmods.com/schedule1/mods/2360) · [GitHub](https://github.com/DooDesch-Mods/ScheduleOne-Sideload/releases/latest)

> Your RV got blown up in the intro? Now you can fix it. A tracked side quest sends you
> from Donna at the motel to Mrs. Ming to Marco the mechanic, with dead-drop errands, a
> haggled price and a repair cinematic. A second quest then takes you through the engine and the
> workshop floor.

![Version](https://img.shields.io/badge/version-4.5.8-blue)
![Game](https://img.shields.io/badge/game-Schedule%20I-purple)
![MelonLoader](https://img.shields.io/badge/MelonLoader-0.7.3+-green)
![S1API](https://img.shields.io/badge/S1API-required-orange)
[![Discord](https://mods.doodesch.de/img/badge.svg)](https://mods.doodesch.de) [![Polyfill](https://polyfill.doomods.com/badge/rvrepairvan.svg)](https://polyfill.doomods.com/mod/rvrepairvan)

[![MLVScan RVRepairVan.dll](https://mlvscan.com/attestations/att_GojjE-4b0lNBcnIqRpbX3Rez/badge.svg)](https://mlvscan.com/attestations/att_GojjE-4b0lNBcnIqRpbX3Rez)

![The RV driving through town at dusk](https://raw.githubusercontent.com/DooDesch-Mods/ScheduleOne-RVRepairVan/main/docs/img/header.jpg)

## Features

- **"Back on the Road" questline.** After the RV is wrecked in the intro, the quest starts
  on its own: Donna at the motel -> Mrs. Ming (a dead-drop crate) -> Marco at the docks.
  Native S1API dialogue, journal and quest tracker.
- **"Home on Wheels" questline** after the repair: ask Marco, get the engine running, drive the RV
  onto his lot, put in the workshop floor.
- **Haggling.** Marco normally charges $50,000. Mrs. Ming's name gets it to $10,000. Ask
  him to go lower, fetch his package, then hold out packaged product for up to $500 off each.
- **Carried quest items** in dead drops (a crate, a package). Lose one and the owner wants
  $500.
- **Repair cinematic** when you pay. Plays in both modes.
- **Marco's build-outs** once the RV stands again: an engine to drive the RV anywhere
  ($10,000), room for a crew of three ($15,000) and a loading dock for your supplier ($25,000).
  The roof hatch opens with E from inside. It shuts while you drive and opens again when you get up.
- **Marco's Bodyshop**: drive the RV onto the lot in front of his garage. Paint it in two
  colours (shell and trim), take the interior out part by part (each paid once, then free to switch) and buy the workshop
  floor ($7,500) to build on every bit of free floor.
- **Save intercom** on the RV wall, like in every other property.
- **Save-bound progress** - quest and repair live in the game save.
- **Simple mode** (`QuestMode = Simple`): skip the story, just pay Marco the flat price.

![Wrecked RV](https://raw.githubusercontent.com/DooDesch-Mods/ScheduleOne-RVRepairVan/main/docs/img/wreck.jpg)
![Repaired RV](https://raw.githubusercontent.com/DooDesch-Mods/ScheduleOne-RVRepairVan/main/docs/img/repaired.jpg)
![Crew at work in the RV](https://raw.githubusercontent.com/DooDesch-Mods/ScheduleOne-RVRepairVan/main/docs/img/crew.jpg)

## Requirements

- **Schedule I** `0.4.7f12`, `0.4.8` and `0.4.9` (IL2CPP) with **MelonLoader 0.7.3+**.
- **S1API 3.2.5+** (pulled in as a dependency).
- **Chassis 1.16.1+**, **Marco's Bodyshop 1.5.0+** and **Sideload 1.38.5+** (pulled in as dependencies).

## Settings

`Enabled`, `QuestMode` (Questline / Simple), `RepairPrice` (1500, Simple + floor),
`BasePriceNoReferral` (50000), `BasePriceWithReferral` (10000), `MinSampleDiscount` (100),
`MaxSampleDiscount` (500), `UpgradesEnabled`, one price per build-out and interior part,
`CrewSize` (3), `BuildGridExtraTiles` (96), `InstantRepair`, `RepairTakesADay`. Editable in
`UserData/MelonPreferences.cfg`.

## Community

[![DooDesch Mods on Discord](https://mods.doodesch.de/img/card.svg)](https://mods.doodesch.de)

Join the DooDesch Mods Discord: update pings, polls on what comes next, and playtests of new mods.

## License

MIT. See the included LICENSE.md.

This mod is written with help from generative AI tools (Anthropic Claude, OpenAI Codex).

If you have fun with it, a like on the [Thunderstore page](https://thunderstore.io/c/schedule-i/p/DooDesch/RVRepairVan/) really helps other people find it (thumbs up next to Download, you need to be logged in) - ty either way, and lemme know if anything breaks or you've got ideas

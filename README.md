# Hornet Cloak Color

Recolor **Hornet’s cloak** in *Hollow Knight: Silksong* with presets or a custom hex/RGB color. Cosmetic only — does not touch gameplay.

## Solo & Multiplayer (SSMP)

- **Solo play:** Works out of the box without SSMP installed.
- **Multiplayer ([SSMP](https://thunderstore.io/c/hollow-knight-silksong/p/SSMP/SSMP/)):** Optional. When SSMP is installed, cloak colors, saturation boost, map icon colors, and optional floating **username colors** synchronize across all players.
  - Hornet Cloak Color tints existing markers. The game and compass mods control your own marker. SSMP controls when and where remote markers appear.
  - Because SSMP requires exact networked addon `(name, version)` matching on join, **the server and all joining clients must run the exact same version of HornetCloakColor** (e.g. `2.1.0` with `2.1.0`) when using it in multiplayer.

## Requirements & Installation

- **Game:** Hollow Knight: Silksong, BepInEx, and **Silksong.ModMenu (1.0.0+)**.
- **Client plugin folder** (standard Thunderstore / r2modman layout): keep **`HornetCloakColor.dll`**, **`HornetCloakColor.Protocol.dll`**, **`HornetCloakColor.SSMP.Server.dll`**, **`HornetCloakColor.SSMP.Client.dll`**, and the **`CloakMasks/`** folder together.
  - **Upgrading from v1.x:** Delete the old **`HornetCloakColor.SSMP.dll`** (and `cloak_palette.json`; debug/mask-authoring toggles now live in `BepInEx/config/hornet.cloak.color.debug.cfg` and must be transferred manually if customized).
- **Dedicated `SSMPServer` hosts:** Copy **`HornetCloakColor.SSMP.Server.dll`** **and** **`HornetCloakColor.Protocol.dll`** into your `SSMPServer` folder (neither has any BepInEx or Unity dependency). If upgrading from v1.x, delete the old **`HornetCloakColor.SSMP.dll`** from `SSMPServer` so SSMP does not register duplicate addons.
  - Optional server rule file: place **`HornetCloakColor.server.json`** beside `HornetCloakColor.SSMP.Server.dll` with `{"customUsernameColorsOverrideTeamColors": true}` to let custom username tints override SSMP team colors when teams are enabled (defaults to `false`).

## Building from source

The release includes compiled shaders. For a fresh checkout, follow the [Unity CLI shader build guide](https://github.com/Michael4d45/HornetCloakColor/blob/main/Shaders/README.md) to generate the Windows, Linux, and macOS bundles before packaging. See [Running the tests](https://github.com/Michael4d45/HornetCloakColor/blob/main/HornetCloakColor.Tests/README.md) for game and SSMP verification.

**Source:** [github.com/Michael4d45/HornetCloakColor](https://github.com/Michael4d45/HornetCloakColor) · **License:** [MIT](https://github.com/Michael4d45/HornetCloakColor/blob/main/LICENSE.txt)

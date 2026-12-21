# Hornet Cloak Color

Recolor **Hornet’s cloak** in *Hollow Knight: Silksong* with presets or a custom hex/RGB color. Cosmetic only — does not touch gameplay.

## Solo & Multiplayer (SSMP)

- **Solo play:** Works out of the box without SSMP installed (zero BepInEx warnings or errors).
- **Multiplayer ([SSMP](https://thunderstore.io/c/hollow-knight-silksong/p/SSMP/SSMP/)):** Optional. When SSMP is installed, cloak colors, saturation boost, map icons, and optional floating **username colors** synchronize across all players.
  - Because SSMP validates networked addon versions on join, **both the server and joining clients must run the same major/minor version of HornetCloakColor** (e.g. `2.0.0`) when using it in multiplayer.

## Requirements & Installation

- **Game:** Hollow Knight: Silksong, BepInEx, and **Silksong.ModMenu (1.0.0+)**.
- **Client plugin folder** (standard Thunderstore / r2modman layout): keep **`HornetCloakColor.dll`**, **`HornetCloakColor.Protocol.dll`**, **`HornetCloakColor.SSMP.Server.dll`**, **`HornetCloakColor.SSMP.Client.dll`**, and the **`CloakMasks/`** folder together.
  - **Upgrading from v1.x:** Delete the old **`HornetCloakColor.SSMP.dll`** (and `cloak_palette.json`, which is now merged into `BepInEx/config/hornet.cloak.color.cfg` under `[Debug]`).
- **Dedicated `SSMPServer` hosts:** Copy **`HornetCloakColor.SSMP.Server.dll`** **and** **`HornetCloakColor.Protocol.dll`** into your `SSMPServer` folder (neither has any BepInEx or Unity dependency). If upgrading from v1.x, delete the old **`HornetCloakColor.SSMP.dll`** from `SSMPServer` so SSMP does not register duplicate addons.

**Source:** [github.com/Michael4d45/HornetCloakColor](https://github.com/Michael4d45/HornetCloakColor) · **License:** [MIT](./LICENSE.txt)

# Running the tests

Use the .NET 10 SDK from the repository root. To select a specific game and SSMP installation, run

```sh
dotnet test HornetCloakColor.Tests -p:SkipThunderstorePack=true -p:SilksongPluginsFolder= \
  -p:SilksongFolder="/path/to/Hollow Knight Silksong" \
  -p:SSMPDll="/path/to/SSMP.dll"
```

The first two properties disable packaging and local plugin installation. The paths can also come from the ignored `SilksongPath.props` file. With no explicit paths, the tests check common Steam locations for Silksong. The build looks for SSMP in the configured game's BepInEx plugins or a sibling SSMP release build.

The SSMP tests exercise the selected DLL's packet reader, writer, update queue, collection unpacker and registered callbacks. They run synchronously without a socket or Unity main thread. Some of those APIs are internal, so review the reflection helpers when upgrading SSMP.

The installed-game tests load the game's managed assemblies in an isolated context and verify the tk2d, hero, compass and SSMP hook targets. If the game cannot be located automatically, those tests report as skipped. An explicitly configured invalid game path fails the checks. Verify zero skipped tests when checking release compatibility.

A live game is still needed to check Harmony patch execution, material changes, scene transitions and multiplayer timing.

See the [2.1 headless benchmark results and limitations](Performance.md).

## Renderer regressions

Run `dotnet run -c Release --project HornetCloakColor.Tests/Headless` separately from xUnit. It compiles the renderer and pool code with managed Unity stand-ins and exits nonzero on a failed assertion. It checks handoffs, detachment notification, external replacements, disabled bodies, texture and collection changes, invalidation and copied cloak materials. Native destruction, actual scanner eligibility and shader output require Unity.

## Linux smoke test

On Ubuntu 26.04 amd64 with the Windows Steam build, BepInEx 5 already unpacked in the game folder and a built SSMP netstandard2.1 directory, run

```sh
bash HornetCloakColor.Tests/run-wine.sh "/path/to/Hollow Knight Silksong" "/path/to/SSMP/bin/Release/netstandard2.1"
```

The script downloads Ubuntu Wine packages into a temporary directory and uses a separate Wine prefix. Allow about 2 GB. It copies the loader, plugins and game executables and links the original game data. It leaves the Steam plugin directory and normal saves alone. Run the printed directory's launch.sh to reuse the test setup. Inspect game/BepInEx/LogOutput.log and game/Player.log for hook registration and exceptions. The standalone process can run without Steam services. Remove the temporary directory after closing Wine to discard test saves and logs.

### In-game screenshots and frame timing

Prefix the smoke-test command with `HCC_RECORDER=1` to add the standalone Cloak Recorder plugin to the isolated game. It starts idle. The plugin observes gameplay and never changes abilities, saves, damage, materials or input. It is excluded from the release. In another terminal, enter the printed Wine directory and run one command at a time during gameplay.

```bash
cd game/CloakDiagnostics
echo arm > command.txt
# Reproduce the action in the game.
echo stop > command.txt
echo snap > command.txt
echo time > command.txt
```

Wait for each command file to disappear before sending another. Each launch has a UTC directory. PNG and text pairs share the Unity frame number. `snap` takes one frame with a hero present. `arm` watches for attack, dash, sprint, hazard death and respawn state changes, clip changes during those actions, entry into clips containing `Attack` even when the attack flag is clear, and visible SpriteFlash activity starting or ending. It stops after 60 captures or `stop`. State bits add together (dash 1, sprint 2, attack 4, hazard death 8, hazard respawn 16, alternate attack 32). Check the crest and clip together. Hazard state alone cannot identify a spike. Match flash hierarchy paths to the actual boss in the room. Newly spawned renderers can take a second to appear in the scan. A flash onset may be much dimmer than its peak.

`time` disarms capture and records 20 seconds of consecutive end-of-frame intervals. It defers command polling until completion. The timing file contains a header followed by raw Stopwatch ticks per frame. Divide by the header frequency for seconds. The companion `.events` file records the initial scene and subsequent changes as interval number, active scene and cumulative generation-zero collection count. These markers help correlate hitches with transitions and collections. See BepInEx/LogOutput.log for percentiles, worst interval, intervals over 50 ms and generation-zero collections. Repeat after warmup with identical scene, resolution, focus and input. Use separate runs for screenshots because synchronous readback and PNG encoding can stall gameplay. Frame intervals include the entire game, display synchronization, Wine and other mods.

#### Reproduction checklist

- In a clear stretch of ground, equip Witch, arm capture, sprint, then attack while holding the dash input. Look for `Dash Attack Antic` and `Dash Attack`, including frames with state 0. Verify both the crest and controller config and inspect the cloak through atlas changes.
- Arm before falling onto spikes. Check for hazard death (8), respawn (16), and recovery. Check the cloak again with `snap` after regaining control.
- In Cradle_03, arm before a hit on Grand Mother Silk. Look for `Silk Boss` in the flash path. A flash on Hero_Hornet alone does not establish boss behavior. Compare with the Default preset at the same phase.
- For a stutter report include the timing file, preset, route, resolution and log. A quiet idle sample cannot rule out a hitch from loading a new atlas or entering combat.

#### Checking a hit and isolating a hitch

Use `echo frames > command.txt` immediately before an attack to record changes of the hero's clip or animation frame, including follow-up clips with no attack flag. It also captures the normal event edges and stops after 60 PNGs. Run at close range against a live enemy. Verify a hit with the enemy flash path or HP change. A dash clip alone only proves execution. The `frame` field is the index within the animation, distinct from the PNG's Unity frame number. Match pose, frame index, camera and flash state between presets. Synchronous capture can skip short frames.

For timing, use separate launches with the entire HornetCloakColor plugin directory inside and outside BepInEx/plugins. Default still loads the plugin. Keep the other plugins, save, resolution, room route, input and warmup the same. Reproduce the action several times in each condition. In the repository root run

```sh
python3 HornetCloakColor.Tests/InGame/timing.py /path/to/session/*-timing.txt
```

Keep the matching `.events` files beside the timing files. The output shows the end time of each interval over 50 ms, scene changes and generation-zero collection observations. Use `--threshold 33.33` for shorter hitches. Compare frame offsets from the same transition. A collection observed during a frame does not measure its duration.

Use `--window 20 40` to print the worst interval from 20 through 40 frames after each scene change. Use `--window -25 -1` for the 25 frames leading into activation. Also check the full trace for hitches that move outside the window. See [mask loading results](MaskPerformance.md) for the Cradle death test.

### Scene scanner profiling

Build a separate diagnostic DLL for the [same reload route](MaskPerformance.md) using

```sh
dotnet build HornetCloakColor.csproj -c Release -p:ProfileScanner=true -p:SilksongPluginsFolder= -p:SkipThunderstorePack=true
```

Copy the four HornetCloakColor DLLs from that build together into the isolated test game's existing mod directory. Keep the mask folder. Launch, repeat the route and preserve the BepInEx log from each build with a unique file name. Convert the logs to CSV with

```sh
python3 HornetCloakColor.Tests/InGame/scanner.py before.log after.log > scans.csv
```

Each completed scan reports elapsed CPU-side wall time in milliseconds since the preceding report. FindUnity and FindTk2d measure the two global searches. WatchUnity and EnrollTk2d accumulate individual renderer checks across coroutine slices. Peak is the longest single call. Hook measures top-level tk2d callbacks between reports, including gameplay and texture creation. Evict measures cleanup after the scan. FindOwner, ApplyOwner and Orphan break down hook routing. ReadPack, CreateR8, WriteR8 and ApplyR8 cover lookup, allocation, filling and submission on the CPU. These include work outside the hook. Each [ScanAtlas] line identifies the frame and whether preparation or first demand triggered a compiled upload. These phases can overlap. Never add the hook and scanner totals or interpret the totals as a single frame. Exclude the initial load when comparing repeat visits. Keep the frame recorder running separately in timing mode. Rebuild without ProfileScanner for distribution.

### Checking GPU masks

Outside a timing run, send `echo masks > command.txt` from the isolated game's CloakDiagnostics directory. This stops armed capture and synchronously reads back every loaded cloak R8 texture. Expect a pause and temporary allocations. Check the log for readback errors before interpreting a file. Repeat after leaving a boss room to check eviction.

Run the following with Pillow installed, using the mask directory from the same build and the recorder's UTC session directory.

```sh
python3 HornetCloakColor.Tests/InGame/masks.py CloakMasks /path/to/session/*-masks.txt
```

The check compares dimensions and SHA-256 of the exact GPU bytes with the source red channel in Unity row order. Shared textures have one entry. Inspect the texture list to confirm the intended atlases are present. A match establishes texture contents only. Material routing, flashes and the final composited image need separate checks.

### Separating managed collections from Unity asset unloading

Use `echo memory > command.txt` for a 20-second timing run with collection diagnostics. The first invocation installs an observation-only Harmony patch on the game's GCManager.ForceCollect in the isolated recorder. It stays installed until the recorder is destroyed. Use a fresh launch for uninstrumented timing. The recorder never requests a collection or changes GC settings.

Copy the matching `.txt`, `.events` and `.memory` files together. Preserve the isolated game's Unity Player.log before the next launch. Analyze one launch at a time.

```sh
python3 HornetCloakColor.Tests/InGame/memory.py --player /path/to/Player.log /path/to/session/*-timing.memory
```

The memory file records the start frame, stopwatch frequency and each forced call's relative frame, elapsed ticks and change in collection count. The script pairs each call with its enclosing frame interval. Compare the sum of the observed collection counts with the total in the event markers. GC.CollectionCount alone cannot establish duration or who requested a collection. Unity prints native unloading separately. Its log lists live object discovery, object mapping, marking and deletion. These lines lack frame IDs, so match the order to a controlled route and avoid adding unload time to a frame or a GC measurement.

For a paired control, remove the entire cloak plugin directory from the **isolated** BepInEx installation while the game is stopped. Keep SSMP, the recorder, graphics settings and starting save identical. Restore the directory before the optimized trial. The mod's startup line and the hero material check identify which build ran. Use three or more visits per launch, report the cold visit and compare whole-run p99 as well as transition peaks.

## Three-client map and reconnect check

Use three isolated game folders, save profiles and SSMP identities. Keep the game build, SSMP, recorder, display settings and starting saves identical. Use a private server. Start a fresh session for each configuration. Compare SSMP alone, SSMP with FreeCompass, then repeat both with the cloak mod on all clients. Remove the complete cloak plugin directory for controls, including the SSMP addons. Check the BepInEx startup log for the plugins actually loaded.

1. Leave the compass unequipped. Join Blue and Green in Moss Grotto. With Global Map Icons off, verify that the cloak mod does not enable remote markers. Enable Global Map Icons, wait for both clients to receive the setting, then leave them stationary.
2. Join Pink from the title screen. Check all three bodies and snapshot Pink before Blue or Green moves. Use a test save with the area map unlocked when checking map views.
3. Hold the quick map open, then capture the wide and zoomed inventory maps separately. Move Blue and Green apart before the zoomed check. Allow the map fade to finish before each snapshot.
4. Disconnect Green. Check that its body and icon disappear on both remaining clients. Rejoin and cross a scene boundary, then return. Check for two remote bodies per client. Compare marker counts with the control and check the color of each marker SSMP creates. Match colors by player, since SSMP can assign a new ID on reconnect.
5. Check the logs for an exception involving the Slash sprite, an Extend FSM state and HeroController.get_SilentInstance. The scanner must avoid initializing the hero during tk2d sprite setup.

Write `snap` to each game's `CloakDiagnostics/command.txt`. In the matching frame text, `equipped` is the actual tool state. FreeCompass can activate the local icon without changing it. SSMP entries report the visibility flag, object presence, active state, renderer visibility, local coordinates and tk2d color. A visible renderer can be occluded by a nearby marker. Inspect the PNG as well. These probes run only on manual snapshots and require no SSMP reference in the recorder.

### SSMP 0.3.2 observations

Compare visibility, marker count and position against the matching control. Only color should change. The game and compass mods own the local marker. SSMP owns remote marker creation, position, visibility and network updates. The [maintainer discussion on SSMP PR 51](https://github.com/Extremelyd1/SSMP/pull/51#issuecomment-4314664182) explains why the zoomed-out overview omits remote icons. [SSMP issue 54](https://github.com/Extremelyd1/SSMP/issues/54) tracks intermittent visibility after joining. [PR 87](https://github.com/Extremelyd1/SSMP/pull/87) proposed an upstream fix and closed without merging.

In the three-client control, the quick map bypassed the public positioning hook. The zoomed map showed peers for Blue and Green, while Pink received positions without visibility flags. Do not force a compass refresh, create missing markers or rebroadcast positions from the cloak addon.

During SSMP skin initialization, check the log for a Knight atlas0 size mismatch. The installed tk2d code calls SetColors while rebuilding geometry, before UpdateMaterial replaces the Seafarer texture with the Knight texture. Hooking SetColors at that point pairs two different atlases. Keep the completed material and color updates hooked and verify that the local and remote bodies still use the appropriate Knight masks after joining and returning to the scene.

A scripted reconnect while already playing can leave the player absent until a scene change, including in the SSMP control. Test title-screen joining separately. The cloak addon does not synthesize scene-entry events or move overlapping map icons.

## Native Linux release checks

Tested the native Steam Linux depot 1030303 (manifest 6884175362890901587), Unity 6000.0.61f1, OpenGL 4.5 on an RTX 3080 Ti, BepInEx 5.4.23.4 and ModMenu. Use separate game folders and separate HOME and XDG_CONFIG_HOME directories for each client. Give each an isolated save. Launch through the Linux BepInEx script from the game directory. Verify the renderer in Player.log and the embedded shader load in BepInEx/LogOutput.log. The Windows game under Wine exercises a different shader bundle.

- **Cold Default preset.** Count MaskCache.LoadMaskFromDisk calls from the title screen through arrival in Tut_01 with authoring off. The previous build made seven calls and this build made zero. In the same room select Azure and then Default. Verify the Knight mask appears on the body and the original ColorFlash material returns. A warm cache alone cannot verify this fix.
- **Missing shader.** In an isolated development build omit the Linux bundle. Switch from Azure to Default and inspect the body material and tk2d sprite color. Both should stay vanilla. The live check simulated an unavailable shader by forcing the initialized shader reference to null.
- **Marker replacement.** Register a remote tint, destroy its GameObject and register a new tint for the same ID before the end of the frame. After Unity destroys the first object, update the color through the registry. The replacement must receive it. An explicit player disconnect still removes the ID.
- **Skin loaders.** Test Patchwork 2.5.0 with MaidHornet 2.0.0 and separately Stitchwork 0.9.2 with the same Knight sheets in its working Spritesheets folder. Inspect the actual replacement art and the cloak through Default, Azure and Default. CustomizerT2D 2.6.0 also ran with the Kasane Teto SynthV pack. It warned about outdated atlas hashes, so check the specific textures you use.
- **Multiplayer.** Two native clients with SSMP 0.3.2 and FreeCompass 1.0.0 connected over loopback. The host used Patchwork and the guest used Stitchwork. Verify local and remote hues on both clients, then watch the guest's Witch dash strike switch between Knight and Scythe atlases. Check an enemy hit separately from a miss. These checks cover the player bodies, not every detached effect.
- **SSMP Essentials.** Repeat the two-client test with Essentials 0.1.2 on both clients. Set the host to Azure and the guest to Emerald, then switch the guest to Magenta during play. In the native Linux run, both clients showed the same colors before and after the change. This check covers cloak sync only.
- **Control findings.** Essentials 0.1.2 logged a missing `isFrostDamage` parameter while patching `HeroController.DoSpecialDamage`. The same error occurred with HornetCloakColor removed. BepInEx also reported a Unity log writer startup error in the control. Retain the separate Unity log for diagnostics.

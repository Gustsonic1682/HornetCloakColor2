# Mask loading in 2.1.0

## What changed

The .NET 10 build compiles the red channel of each shipped PNG into R8 texels in Unity row order. The compiler skips long transparent regions and stores duplicate PNGs once. It runs during the main project build. The game looks up the embedded data by the SHA-256 of the loose PNG. This keeps file edits working and preserves the same-frame mask binding needed for short attacks. The original PNG loader handles new or edited masks and devices without R8 support.

The direct version writes sparse spans into Unity's CPU texture buffer, then calls Apply once and releases the CPU copy. For a 4096² mask it avoids a managed 64 MiB Color32 array and 16 MiB R8 array. The R8 GPU texture still takes 16 MiB. The compiled resource adds about 10 MiB to the DLL and 1.8 MiB to the ZIP. The compiler and its PNG library stay out of the package.

## How to repeat the measurement

Use a disposable save with a Tut_01 respawn point. Test Windows build 33404 at 960×540 under Wine with SSMP 0.3.2 loaded locally, without screenshot capture. For the baseline remove the entire cloak plugin directory. For cloak runs select Azure. Use the same save and restart the game between builds.

1. Enter Cradle_03 at left2 and allow six seconds to settle.
2. Start a 20-second timing sample. After three seconds take lethal damage. In this experiment a separate test driver set health to 1 and called HeroController.TakeDamage with 2 enemy damage. Let the game respawn Hornet in Tut_01.
3. Repeat three times per build. Run `python3 HornetCloakColor.Tests/InGame/timing.py --window 20 40 /path/to/session/*-timing.txt`. Retain the companion events files.
4. Compare both the delayed peak and the entire recording. The delayed window was selected after observing the original hitch. Asset unloading and GC also occur near the transition. Use separate instrumented runs for per-method timings.

These are sequential runs on one machine. Hardware, caching, Wine, background load and the order of Unity callbacks can change the results. The in-game measurements cover local play with SSMP loaded. They do not measure network latency.

## Architecture decisions

- Keep build-time compilation and direct texture writes. A background loader would have to handle placeholder frames, cancellation on scene changes and renderer rebinding. The measured delay can be removed without introducing those states.
- Keep scene-based eviction for now. Pinning the two boss atlases alone would keep another 32 MiB resident between encounters. Consider an explicit memory budget if repeated visits still trigger expensive uploads.
- Investigate scene discovery separately if transition peaks remain a problem. The scanner yields while processing results, but the two FindObjectsByType calls themselves run synchronously. Time those calls and the work in the tk2d callbacks before changing enrollment. Skipping inactive sprites without a replacement activation hook risks missing short-lived crest effects.
- The measurements do not implicate SSMP, color math or shader execution. Keep the protocol and renderer ownership model unchanged. If package size becomes a priority, measure a compressed mask representation against the same frame windows before adopting it.

## Results in milliseconds

| Build | Delayed peak 1 | Delayed peak 2 | Delayed peak 3 | Median of whole-run peaks |
| --- | ---: | ---: | ---: | ---: |
| Plugin removed | 18.42 | 19.30 | 17.66 | 51.54 |
| Original PNG loader | 101.90 | 107.92 | 163.34 | 107.92 |
| Compiled into a staging array | 18.25 | 18.88 | 18.15 | 64.75 |
| Compiled directly into Unity | 20.04 | 19.77 | 18.56 | 59.94 |

The median delayed peak fell 81.7% with direct writes. The staging version had a slightly lower delayed peak. Direct writes avoid the large temporary array and had the lowest whole-run peaks of the two optimized builds. Three repeats cannot establish a reliable difference of a millisecond or two.

A separate instrumented run measured 11.48 ms inside LoadMaskFromDisk for witch_down_slash_follow_up0003, down from 84.11 and 85.23 ms in earlier traces. Two Silk Boss masks loaded together in 23.52 ms, down from 165.96 ms. These include texture creation and Apply on the CPU. GPU completion time was not measured. Timed calls can move relative to scene activation, so the method samples and the delayed window are separate evidence.

## Scene discovery follow-up

The scanner profile used the same route and three visits per build. A is the previous direct-write build. B filters unmasked collections, avoids allocating strings for clean names, and uses the index to check standalone sprites without decoding during discovery. C adds resident, shared standalone animation masks. See the [profiling instructions](README.md#scene-scanner-profiling).

For each visit, add FindUnity, WatchUnity, FindTk2d and EnrollTk2d, then take the median. This is aggregate scanner work spread across coroutine slices. It excludes gameplay hooks, the startup load of Tut_01, and eviction. The hooks include a variable number of gameplay updates, so compare their call counts as well as elapsed time. All three builds used the same instrumentation. A separate test process ran during C's initial load, before the measured route, so the cold-start hook sample is unsuitable for comparison.

B moved texture uploads out of discovery but still loaded three identical 4096² Witch frames separately during the first attack. These took 14.67, 11.29 and 11.30 ms. C loads compiled standalone masks at first non-default appearance and shares GPU textures by compiled entry. It retained 24 paths in 12 textures, 21.24 MiB of R8 data within a 24 MiB budget, and took 29.29 ms on this launch. This is a one-time cost at startup with Azure or when switching away from Default. New, edited and over-budget PNGs still load on demand. Debug dumping bypasses warmup.

| Median CPU-side scan work, ms | Tut_01 | Cradle_03 |
| --- | ---: | ---: |
| A, previous scanner | 65.755 | 50.726 |
| B, discovery filters | 22.644 | 22.887 |
| C, filters and shared frames | 25.349 | 20.670 |

The median slowest single renderer check on tutorial reload fell from 11.872 ms to 0.057 ms. Keep both global searches for coverage of inactive objects and objects that predate hook installation. The larger remaining Cradle cost is in the tk2d callbacks, including atlas loading. The next experiment separates these costs.

## tk2d and boss atlas follow-up

The original driver called GameManager.ChangeToScene. In the installed game that reaches LoadScene through LeftScene(false) and skips SceneTransitionBegan. The direct route loaded two Silk Boss masks on entry. The normal additive route exposed four uploads, two per mask, in the same activation frame on all three baseline runs. The incoming sprites could run Awake before the scene generation advanced. Unloading the previous room then evicted the new masks before the live bindings refreshed.

For this comparison, start a 20-second timing capture in Tut_01. After two seconds, use GameManager.BeginSceneTransition with SceneLoadInfo.SceneName set to Cradle_03 and EntryGateName set to left2. Check the hero after six seconds, then trigger the same lethal hit and return to Tut_01. Repeat three times after the initial load. Align the recorder's start frame with the first Cradle_03 marker. The previous reload-only measurements began inside the Cradle and cannot measure entry.

D adds phase counters to the previous build. E moves eviction to the end of the scan, creates uninitialized R8 buffers and clears each once using Unity's native MemClear before writing sparse spans. It prepares the two compiled Cradle masks on successive frames after SceneTransitionBegan, at most 16 MiB each. No additional boss textures are pinned across rooms. An early activation cancels preparation. Direct loads, edited masks, unsupported formats and debug dumps keep their demand path. In the menu load experiment the hero's first binding preceded preparation, so the release omits the ineffective menu warmup.

| Median per visit, three visits each | D | E |
| --- | ---: | ---: |
| Top-level tk2d calls | 797 | 798 |
| Owner lookup, ms | 0.854 | 1.091 |
| Owned sprite updates, ms | 3.987 | 4.683 |
| Orphan route, ms | 27.389 | 4.268 |
| All callbacks between reports, ms | 32.275 | 10.420 |
| Slowest callback, ms | 13.067 | 0.117 |
| All compiled loads between reports, ms | 48.859 | 14.001 |
| Cradle activation frame, ms | 153.81 | 117.73 |
| Whole recording p99, ms | 23.91 | 32.75 |

Loads include the four boss uploads plus one Bone Beast load in D, and only the two boss uploads in E. Sum ReadPack, CreateR8, WriteR8 and ApplyR8 per visit before taking the median. Hook and load times overlap. The six E preparation frames were 17–23 frames ahead of activation and lasted 12.38–23.97 ms. None crossed 25 ms. Owner lookup remained about 1 ms across roughly 800 calls, so caching ancestry across reparenting and SSMP ownership changes has little justification.

The E session showed 74–95 ms spikes 35–73 frames after entry on two visits. The scanner had finished, and no further boss masks loaded then. Other CPU-intensive processes were running during the session. These sequential samples cannot attribute those spikes or establish an improvement in overall frame pacing. Keep the activation metric and whole-run p99 separate.

F repeated the same route with the release DLLs and profiler disabled. Activation took 302.89, 108.85 and 139.90 ms. The median was 139.90 ms and median whole-run p99 was 27.30 ms. This is a noisy result. The measured reduction inside the callbacks is much clearer than the change in the complete frame.

In a separate untimed visit, the Silk Boss renderer used atlas0 and the finger blades used atlas1. GPU readback checks compare the entire red channel against the PNG, including the zero regions skipped by the sparse compiler. Run the [GPU check](README.md#checking-gpu-masks) separately from frame timing.

The release build matched all 26 loaded masks in Cradle_03 and all 24 in Tut_01 after death. The only two entries removed were Silk Boss Cln/atlas0 and atlas1, totaling 32 MiB of R8 texels.

## Asset unloading and garbage collection

The installed Assembly-CSharp SceneLoad.BeginRoutine can request cleanup or call GCManager.Collect. SceneLoad.TryClearMemory calls Resources.UnloadUnusedAssets and can call GCManager.ForceCollect. The latter switches the GC mode, calls System.GC.Collect and restores the mode. The isolated [memory recorder](README.md#separating-managed-collections-from-unity-asset-unloading) measures that method and observes collection counts separately. No production hook or change to game cleanup was needed.

The experiment repeated the normal gate route above in three fresh processes with SSMP 0.3.2. Run order was previous release, entire cloak plugin removed, then optimized release. Each recorded three 20-second visits including the first Cradle entry. The first two processes also sampled GC.GetAllocatedBytesForCurrentThread. Unity Mono returned zero throughout, so those samples were discarded and the probe removed. The final recorder keeps forced call durations and collection counts. The Unity log contained one additional unload summary per visit. Its native times may overlap other work and have no frame IDs.

Across both initial builds the loaded-object count rose by 48 per repeat. The cloak build had 68 more objects at each corresponding unload. Three visits cannot establish long-term retention, but the growth seen here also occurred with the plugin removed. Marking reachable objects was the largest native phase. Disabling forced collections or suppressing unloading could retain assets across rooms for the entire game and other plugins.

The SSMP source creates the Username object directly under the player container, including the local HeroController. The hero mesh scan now resolves it once per scan and checks ancestry against that transform. The headless regression covers late attachment, a submesh and release. The sprite discovery pass still checks each renderer's own name, then reuses the sprite-only decision for repeated sprite IDs until the next yield. The cache stores no Unity object references and bypasses the authoring dump path. The material fallback also reuses the source name from its first lookup.

| Median, ms | Mod removed | Before | Optimized |
| --- | ---: | ---: | ---: |
| Entry frame | 104.54 | 109.62 | 126.68 |
| Native asset unloading | 48.08 | 54.76 | 47.61 |
| Native marking within unload | 31.56 | 34.08 | 33.52 |
| Forced collection on entry | 42.05 | 44.18 | 43.40 |
| Forced collection on return | 39.82 | 42.75 | 41.74 |
| Whole-run p99 | 20.52 | 19.99 | 20.01 |

All 18 collections were accounted for by the game calling ForceCollect. Every visit showed one call on entry and one three frames after returning to Tut_01. The optimized entry median increased, including a 69.20 ms collection on visit two. The three sequential visits do not establish an overall frame-time improvement. A stronger test would alternate builds across more launches, reporting the first visit separately and blocking by concurrent machine load.

After timing, paired checks on the same live objects alternated the old and new filters three times per room. The username test ran 64 passes per batch over 162 hero meshes without a connected player label. Median time per pass fell from 111 to 0.99 microseconds in Tut_01 and from 93 to 0.78 microseconds in Cradle_03. The accelerated batches showed no measurable managed heap increase. Heap deltas are estimates from GC.GetTotalMemory(false), not allocation counts.

For sprite selection, the benchmark cleared the cache every 500 renderers to approximate a slice. Production uses the existing 1.5 ms time budget. Decisions matched across 6,968 tutorial renderers and 5,978 Cradle renderers. Median filter time fell from 17.74 to 11.10 ms and from 8.42 to 5.20 ms respectively. Median managed heap growth per pass fell from 1,474,560 to 872,448 bytes and from 1,236,992 to 778,240 bytes. No collections occurred within these batches. These are isolated filter costs, excluding Unity's scene search and watcher application. Live SSMP networking and custom label hierarchies were not exercised.

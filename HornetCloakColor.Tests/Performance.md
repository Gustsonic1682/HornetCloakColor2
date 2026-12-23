# 2.1.0 headless performance comparison

These informal measurements include the post-review texture and collection checks.
The harness reconstructs the measured 2.0 paths from commit 209e99e and the client fix in Headless/ClientAddon.patch. It exposes the fake test host to the benchmark. The renderer sources on those paths were unchanged from that commit.

Run `taskset -c 2 bash HornetCloakColor.Tests/Headless/compare.sh /absolute/path/to/SSMP.dll` on Linux with .NET 10, Python 3 and that commit available locally. Select another available CPU if needed. The script prints the temporary results directory. Renderer columns are scenario, nanoseconds per step, allocated bytes per batch, hierarchy scans, property checks, mask lookups, negative-cache checks and clones. State columns are whether the operation included connect and forget, nanoseconds per operation and allocated bytes per batch.

Both versions ran in Release on .NET 10, pinned to CPU 2 with tiered compilation disabled. Runs alternated in 2.0, 2.1, 2.1, 2.0 order. Values are median elapsed time per operation. Percentages use the unrounded medians.

| Workload | 2.0 | 2.1 | Time saved |
| --- | ---: | ---: | ---: |
| 64 masked meshes | 1,539 ns | 693 ns | 55.0% |
| 32 masked and 32 unmasked | 1,903 ns | 763 ns | 59.9% |
| 8 of 64 materials replaced per step | 2,601 ns | 1,342 ns | 48.4% |
| Remote update and two lookups | 32.74 ns | 28.10 ns | 14.2% |
| Same operation with connect and forget | 47.47 ns | 40.09 ns | 15.6% |

## Renderer work

Each step ran the mod's LateUpdate and pre-draw paths with stand-ins for Unity objects, hierarchy traversal and mask resolution. Each process warmed up for 3,000 steps per case. Each median covers 18 batches of 10,000 steps.

Both versions scanned the hierarchy 2,500 times per batch and created zero additional material clones after warmup. Material property checks fell from 1,280,000 per batch to zero for stable and mixed meshes, and to 80,000 for replacements. Both versions still resolved 80,000 masks for replacements. Repeated negative-cache checks fell from 640,000 to zero in the mixed case.

## Multiplayer work

The actual client add-on processed a reused full delta with increasing revisions across 64 player IDs, then read back the map color and username tint. The second case also connected and forgot the player on each iteration. A fake runtime host isolated state management from Unity and transport. Each process warmed up for 100,000 operations per case. Each median covers 22 batches of 500,000 operations.

## Limits

Both versions recorded zero managed bytes allocated on the measured thread inside the warmed loops. Setup, cold caches, native allocations, network traffic and GPU work are outside these measurements. These numbers describe isolated managed work. Live profiling is needed to measure frame time and check Harmony callbacks, scene transitions, atlas changes and remote spawn timing.

using HornetCloakColor.Shared;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HornetCloakColor.Client
{
    // Compile with -p:ProfileScanner=true. The normal build omits all call sites.
    internal static class ScannerProfile
    {
        internal enum Phase
        {
            FindUnity, WatchUnity, FindTk2d, EnrollTk2d, Hook, Evict,
            FindOwner, ApplyOwner, Orphan, ReadPack, CreateR8, WriteR8, ApplyR8
        }

        private struct Sample
        {
            public long Start, Total, Peak;
            public int Count, Depth;
        }

        private static readonly Sample[] Samples = new Sample[System.Enum.GetValues(typeof(Phase)).Length];

        [System.Diagnostics.Conditional("PROFILE_SCANNER")]
        internal static void Begin(Phase phase)
        {
            ref var s = ref Samples[(int)phase];
            if (s.Depth++ == 0) s.Start = Stopwatch.GetTimestamp();
        }

        [System.Diagnostics.Conditional("PROFILE_SCANNER")]
        internal static void End(Phase phase)
        {
            ref var s = ref Samples[(int)phase];
            if (--s.Depth != 0) return;
            var ticks = Stopwatch.GetTimestamp() - s.Start;
            s.Total += ticks;
            if (ticks > s.Peak) s.Peak = ticks;
            s.Count++;
        }

        [System.Diagnostics.Conditional("PROFILE_SCANNER")]
        internal static void Report()
        {
            var ms = 1000d / Stopwatch.Frequency;
            for (int i = 0; i < Samples.Length; i++)
            {
                var s = Samples[i];
                // An exception in an instrumented operation can leave a partial sample.
                // Drop it at this boundary so later visits still produce useful reports.
                Samples[i] = default;
                if (s.Count == 0 || s.Depth != 0) continue;
                Log.Info(System.FormattableString.Invariant($"[ScanProfile] {SceneManager.GetActiveScene().name} {Time.frameCount} {(Phase)i} {s.Count} {s.Total * ms:F3} {s.Peak * ms:F3}"));
            }
        }
    }
}

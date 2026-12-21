using System.Collections;
using System.Collections.Generic;
using HornetCloakColor.Shared;
using UnityEngine;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Pure generation/latest-appearance tracker for <see cref="MpRemoteCloakReapply"/> so overlapping
    /// remote cosmetic updates never apply stale snapshots over newer ones.
    /// </summary>
    internal sealed class RemoteReapplyTracker
    {
        private readonly struct State
        {
            public readonly int Generation;
            public readonly CloakNetAppearance Appearance;

            public State(int generation, CloakNetAppearance appearance)
            {
                Generation = generation;
                Appearance = appearance;
            }
        }

        private readonly Dictionary<int, State> _byTargetId = new();

        internal int Register(int targetId, CloakNetAppearance appearance)
        {
            var nextGen = _byTargetId.TryGetValue(targetId, out var prev) ? prev.Generation + 1 : 1;
            _byTargetId[targetId] = new State(nextGen, appearance);
            return nextGen;
        }

        internal bool TryGetCurrent(int targetId, int expectedGeneration, out CloakNetAppearance appearance)
        {
            if (_byTargetId.TryGetValue(targetId, out var state) && state.Generation == expectedGeneration)
            {
                appearance = state.Appearance;
                return true;
            }

            appearance = default;
            return false;
        }

        internal void Complete(int targetId, int expectedGeneration)
        {
            if (_byTargetId.TryGetValue(targetId, out var state) && state.Generation == expectedGeneration)
                _byTargetId.Remove(targetId);
        }

        internal void Clear() => _byTargetId.Clear();
    }

    /// <summary>
    /// Remote SSMP bodies run through <see cref="SSMP.Game.Client.PlayerManager.SpawnPlayer"/> skin setup and
    /// tk2d initialization after our tint runs; materials can be reset on subsequent frames. Reapply over several
    /// frames so cloak shader + masks stick. Supersedes any in-flight reapply for the same remote player so
    /// rapid slider/color updates never stomp newer colors with older snapshots.
    /// </summary>
    internal static class MpRemoteCloakReapply
    {
        private static readonly RemoteReapplyTracker Tracker = new();
        private static readonly Dictionary<int, Coroutine> ActiveCoroutines = new();

        internal static void Schedule(GameObject? playerObject, CloakNetAppearance appearance)
        {
            if (playerObject == null) return;
            var plugin = HornetCloakColorPlugin.Instance;
            if (plugin == null) return;

            var id = playerObject.GetInstanceID();
            if (ActiveCoroutines.TryGetValue(id, out var existing) && existing != null)
            {
                plugin.StopCoroutine(existing);
                ActiveCoroutines.Remove(id);
            }

            var gen = Tracker.Register(id, appearance);
            var co = plugin.StartCoroutine(ReapplyRoutine(playerObject, id, gen));
            ActiveCoroutines[id] = co;
        }

        private static IEnumerator ReapplyRoutine(GameObject playerObject, int targetId, int generation)
        {
            try
            {
                // Let SpawnPlayer / SkinManager / animator finish mutating materials first.
                yield return null;

                const int passes = 5;
                for (var i = 0; i < passes; i++)
                {
                    if (!playerObject || !Tracker.TryGetCurrent(targetId, generation, out var appearance))
                        yield break;

                    CloakColorApplier.Apply(
                        playerObject,
                        appearance.Color,
                        appearance.TextureSaturationMultiplier);
                    playerObject.GetComponent<CloakRecolor>()?.ForceHierarchyRefresh();
                    yield return null;
                }
            }
            finally
            {
                Tracker.Complete(targetId, generation);
                if (ActiveCoroutines.ContainsKey(targetId) && !Tracker.TryGetCurrent(targetId, generation, out _))
                    ActiveCoroutines.Remove(targetId);
            }
        }
    }
}

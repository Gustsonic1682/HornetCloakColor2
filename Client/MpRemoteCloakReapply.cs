using System.Collections;
using System.Collections.Generic;
using HornetCloakColor.Protocol;
using HornetCloakColor.Shared;
using UnityEngine;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Remote SSMP bodies run through <c>SSMP.Game.Client.PlayerManager.SpawnPlayer</c> skin setup and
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

        internal static void Cancel(GameObject? playerObject)
        {
            if (playerObject == null) return;
            var id = playerObject.GetInstanceID();
            var plugin = HornetCloakColorPlugin.Instance;

            if (ActiveCoroutines.TryGetValue(id, out var existing))
            {
                if (existing != null && plugin != null)
                    plugin.StopCoroutine(existing);
                ActiveCoroutines.Remove(id);
            }

            // Bump generation so any racing step immediately exits.
            Tracker.Register(id, CloakNetAppearance.Default);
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
                if (Tracker.TryGetCurrent(targetId, generation, out _))
                {
                    Tracker.Complete(targetId, generation);
                    ActiveCoroutines.Remove(targetId);
                }
            }
        }
    }
}

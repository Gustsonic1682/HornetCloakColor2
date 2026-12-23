using System.Collections;
using System.Collections.Generic;
using HornetCloakColor.Protocol;
using HornetCloakColor.Shared;
using UnityEngine;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// SSMP sets up the skin before PlayerEnterSceneEvent. Later animation or skin updates
    /// can still replace materials. Reapply over several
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

        internal static void CancelAll()
        {
            Tracker.Clear();
            var plugin = HornetCloakColorPlugin.Instance;
            if (plugin != null)
                foreach (var coroutine in ActiveCoroutines.Values)
                    if (coroutine != null) plugin.StopCoroutine(coroutine);
            ActiveCoroutines.Clear();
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

            Tracker.Cancel(id);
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
                    if (!playerObject || !playerObject.activeInHierarchy || !Tracker.TryGetCurrent(targetId, generation, out var appearance))
                        yield break;

                    CloakColorApplier.ApplyRemote(playerObject, appearance);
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

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using HornetCloakColor.Protocol;
using HornetCloakColor.Shared;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Event-driven scene coordinator for orphan Hornet sprites (steam-vent recoil, item-get pose,
    /// <c>Knight Spike Death(Clone)</c>, diving-bell <see cref="SpriteRenderer"/>s) and scene-unload
    /// eviction of transient masks.
    ///
    /// <para>
    /// Discovery runs via <see cref="CloakTk2dHarmonyPatcher"/> (<c>Awake</c> + <c>UpdateMaterial</c>)
    /// plus a single budget-sliced scan on <see cref="SceneManager.activeSceneChanged"/> for pre-placed
    /// inactive <see cref="SpriteRenderer"/>s — no periodic <c>FindObjectsByType</c> polling.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(10000)]
    [DisallowMultipleComponent]
    internal class CloakSceneScanner : MonoBehaviour
    {
        public static CloakSceneScanner? Instance { get; private set; }

        private const double SceneScanBudgetMs = 1.5;

        private CloakColor _color = CloakColor.Default;
        private readonly CloakMaterialPool<Material> _materialPool = new();

        private readonly HashSet<int> _loggedTextureIds = new();
        private readonly HashSet<int> _loggedRendererIds = new();

        private readonly List<MeshRenderer> _eligibleCache = new();
        private readonly Dictionary<MeshRenderer, tk2dBaseSprite> _eligibleSprite = new();
        private readonly HashSet<MeshRenderer> _eligibleSet = new();

        private bool _pendingSceneScan = true;
        private Coroutine? _scanCo;

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            var go = new GameObject("HornetCloakColorSceneScanner");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<CloakSceneScanner>();
        }

        internal static void ReleaseEligibleUnderTransform(Transform? heroRoot)
        {
            if (Instance == null || heroRoot == null) return;
            Instance.RemoveEligibleUnderRoot(heroRoot);
        }

        public static void SetColor(CloakColor color)
        {
            EnsureCreated();
            Instance!._color = color;
            CloakMaterialApplier.InvalidateAll();
        }

        private void OnEnable()
        {
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private void OnDisable()
        {
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
        }

        private void OnDestroy()
        {
            _materialPool.DestroyAll(CloakMaterialApplier.DestroyMaterial, CloakMaterialApplier.IsMaterialAlive);
        }

        private void OnSceneUnloaded(Scene _)
        {
            CloakMaskManager.EvictTransientMasks();
        }

        private void OnActiveSceneChanged(Scene from, Scene to)
        {
            CloakMaskManager.OnActiveSceneChanged();
            _pendingSceneScan = true;

            if (_scanCo != null)
            {
                StopCoroutine(_scanCo);
                _scanCo = null;
            }

            // Preserve surviving renderers already enrolled during additive scene load (e.g. new room Awake)
            // instead of destroying their pooled clones; prune only dead renderers and dead source materials.
            for (var i = _eligibleCache.Count - 1; i >= 0; i--)
            {
                var renderer = _eligibleCache[i];
                if (renderer == null)
                {
                    _eligibleCache.RemoveAt(i);
                    _eligibleSet.Remove(renderer!);
                    _eligibleSprite.Remove(renderer!);
                }
            }

            _materialPool.PruneDead(CloakMaterialApplier.IsMaterialAlive, CloakMaterialApplier.DestroyMaterial);
            CloakMaterialApplier.InvalidateAll();
            _loggedRendererIds.Clear();
        }

        private void LateUpdate()
        {
            _materialPool.PruneDead(CloakMaterialApplier.IsMaterialAlive, CloakMaterialApplier.DestroyMaterial);

            if (_pendingSceneScan && _scanCo == null)
            {
                _pendingSceneScan = false;
                _scanCo = StartCoroutine(OneShotSceneScanCo());
            }

            ApplyEligibleCache();
        }

        private void RemoveEligibleUnderRoot(Transform root)
        {
            for (var i = _eligibleCache.Count - 1; i >= 0; i--)
            {
                var renderer = _eligibleCache[i];
                if (renderer == null)
                {
                    _eligibleCache.RemoveAt(i);
                    continue;
                }

                if (!IsTransformUnderAncestor(renderer.transform, root))
                    continue;

                _eligibleCache.RemoveAt(i);
                _eligibleSet.Remove(renderer);
                _eligibleSprite.Remove(renderer);
                CloakMaterialApplier.InvalidateRenderer(renderer);
            }
        }

        /// <summary>
        /// Called from <see cref="CloakTk2dHarmonyPatcher"/> on sprite spawn or material/color updates.
        /// Enrolls eligible orphan sprites immediately and applies tint on the same frame.
        /// </summary>
        internal static void OnTk2dSpriteUpdated(tk2dBaseSprite sprite)
        {
            if (Instance == null || sprite == null)
                return;

            var tr = sprite.transform;
            if (CloakRecolor.TryFindEnclosing(tr) != null
                || IsUnderLocalHero(tr)
                || IsUnderSsmpPlayerContainer(tr))
                return;

            var renderer = sprite.GetComponent<MeshRenderer>();
            if (renderer == null)
                return;

            if (Instance._eligibleSet.Contains(renderer))
            {
                CloakMaterialApplier.InvalidateRenderer(renderer);
                Instance._eligibleSprite[renderer] = sprite;
                CloakMaterialApplier.Apply(
                    renderer,
                    sprite,
                    Instance._color,
                    useCloakShader: true,
                    Instance._materialPool);
                return;
            }

            var shared = renderer.sharedMaterial;
            if (shared != null && shared.HasProperty(CloakShaderManager.MainTexId))
            {
                var tex = shared.mainTexture;
                if (tex != null)
                {
                    var collName = sprite.Collection != null ? sprite.Collection.name : null;
                    if (CloakMaskManager.IsMaskConfirmedAbsentForBinding(tex, collName, shared.name))
                        return;
                }
            }

            Instance.TryEnrollEligible(sprite, source: "Tk2dHook");
        }

        private static bool TryEvaluateScannerEligibility(
            MeshRenderer renderer,
            tk2dBaseSprite sprite,
            out bool wouldLogMissingMask)
        {
            wouldLogMissingMask = false;

            if (renderer == null || sprite == null) return false;

            var shared = renderer.sharedMaterial;
            if (shared == null || !shared.HasProperty(CloakShaderManager.MainTexId)) return false;

            var tex = shared.mainTexture;
            if (tex == null) return false;

            if (IsUnderSsmpPlayerContainer(renderer.transform)) return false;
            if (IsUnderLocalHero(renderer.transform)) return false;
            if (renderer.GetComponentInParent<CloakRecolor>() != null) return false;
            if (IsCompassIcon(renderer.transform)) return false;

            var collectionName = sprite.Collection != null ? (sprite.Collection.name ?? string.Empty) : string.Empty;
            if (CloakMaskManager.TryGetMaskForMainTexture(tex, collectionName, out _, shared.name))
                return true;

            wouldLogMissingMask = true;
            return false;
        }

        private void TryEnrollEligible(tk2dBaseSprite sprite, string source)
        {
            var renderer = sprite.GetComponent<MeshRenderer>();
            if (renderer == null || _eligibleSet.Contains(renderer)) return;

            if (!TryEvaluateScannerEligibility(renderer, sprite, out var wouldLogMissingMask))
            {
                if (wouldLogMissingMask)
                    MaybeLogIgnoredTexture(renderer, sprite);
                return;
            }

            _eligibleSet.Add(renderer);
            _eligibleCache.Add(renderer);
            _eligibleSprite[renderer] = sprite;

            if (CloakDebugConfig.DebugLogging && _loggedRendererIds.Add(renderer.GetInstanceID()))
            {
                var tex = renderer.sharedMaterial != null ? renderer.sharedMaterial.mainTexture : null;
                var texName = tex != null ? tex.name : "(null)";
                var texId = tex != null ? tex.GetInstanceID() : 0;
                var collectionName = sprite.Collection != null ? (sprite.Collection.name ?? string.Empty) : string.Empty;
                Log.Info($"[Scanner/{source}] Tinting masked orphan renderer '{FormatTransformPath(renderer.transform)}' " +
                         $"(tex={texName}, collection='{collectionName}', id={texId})");
            }

            CloakMaterialApplier.Apply(
                renderer,
                sprite,
                _color,
                useCloakShader: true,
                _materialPool);
        }

        private void MaybeLogIgnoredTexture(MeshRenderer renderer, tk2dBaseSprite sprite)
        {
            if (!CloakDebugConfig.DebugLogging) return;
            var shared = renderer.sharedMaterial;
            if (shared == null || !shared.HasProperty(CloakShaderManager.MainTexId)) return;
            var tex = shared.mainTexture;
            if (tex == null || !_loggedTextureIds.Add(tex.GetInstanceID())) return;

            var collectionName = sprite.Collection != null ? (sprite.Collection.name ?? string.Empty) : string.Empty;
            Log.Info($"[Scanner] Ignored texture (no CloakMasks PNG): {tex.name} " +
                     $"(id={tex.GetInstanceID()}) on '{FormatTransformPath(renderer.transform)}' " +
                     $"(collection='{collectionName}')");
        }

        /// <summary>
        /// One-shot budget-sliced scan run once per scene load to enroll pre-placed inactive
        /// <see cref="SpriteRenderer"/>s (e.g. diving-bell grab) and any tk2d sprites already alive
        /// before hooks ran. Runtime spawns and material swaps are handled directly by Harmony hooks.
        /// </summary>
        private IEnumerator OneShotSceneScanCo()
        {
            var sw = Stopwatch.StartNew();

            var spriteRenderers = FindObjectsByType<SpriteRenderer>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            if (spriteRenderers != null)
            {
                foreach (var sr in spriteRenderers)
                {
                    if (sr != null)
                        CloakSpriteRendererTint.Watch(sr);

                    if (sw.Elapsed.TotalMilliseconds > SceneScanBudgetMs)
                    {
                        yield return null;
                        sw.Restart();
                    }
                }
            }

            yield return null;

            var sprites = FindObjectsByType<tk2dSprite>(FindObjectsSortMode.None);
            if (sprites != null)
            {
                foreach (var sprite in sprites)
                {
                    if (sprite != null)
                        TryEnrollEligible(sprite, source: "SceneLoad");

                    if (sw.Elapsed.TotalMilliseconds > SceneScanBudgetMs)
                    {
                        yield return null;
                        sw.Restart();
                    }
                }
            }

            _scanCo = null;
        }

        private void ApplyEligibleCache()
        {
            for (var i = _eligibleCache.Count - 1; i >= 0; i--)
            {
                var renderer = _eligibleCache[i];
                if (renderer == null)
                {
                    _eligibleCache.RemoveAt(i);
                    _eligibleSet.Remove(renderer!);
                    _eligibleSprite.Remove(renderer!);
                    continue;
                }

                _eligibleSprite.TryGetValue(renderer, out var sprite);
                CloakMaterialApplier.Apply(
                    renderer,
                    sprite,
                    _color,
                    useCloakShader: true,
                    _materialPool);
            }
        }

        private static bool IsCompassIcon(Transform t) =>
            t != null && t.name.StartsWith("Compass Icon", StringComparison.Ordinal);

        private static bool IsTransformUnderAncestor(Transform t, Transform ancestor)
        {
            for (var p = t; p != null; p = p.parent)
            {
                if (p == ancestor)
                    return true;
            }

            return false;
        }

        private static bool IsUnderLocalHero(Transform t)
        {
            var hero = HeroController.SilentInstance;
            return hero != null && IsTransformUnderAncestor(t, hero.transform);
        }

        private static bool IsUnderSsmpPlayerContainer(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
            {
                if (p.name.StartsWith(SsmpSceneNames.PlayerContainerPrefix, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        internal static string FormatTransformPath(Transform? t)
        {
            if (t == null) return "(null)";
            var sb = new StringBuilder();
            while (t != null)
            {
                if (sb.Length > 0) sb.Insert(0, '/');
                sb.Insert(0, t.name);
                t = t.parent;
            }
            return sb.ToString();
        }
    }
}

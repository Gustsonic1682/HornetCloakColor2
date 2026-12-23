using System.Collections.Generic;
using HornetCloakColor.Shared;
using UnityEngine;
using UnityEngine.Rendering;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Per-player behaviour that keeps cloak tint applied across animation / material swaps.
    /// Walks <b>all</b> <see cref="MeshRenderer"/>s under the player (including children and
    /// inactive objects). Some Hornet animations use separate renderers or layers; only
    /// touching the root missed those frames.
    ///
    /// This component owns the renderers in its hierarchy. <see cref="CloakSceneScanner"/>
    /// applies the same cloak treatment to orphan <c>tk2dSprite</c>s whose atlases have
    /// mask PNGs under <c>CloakMasks/</c>.
    ///
    /// Mesh renderers are cached and the hierarchy is re-scanned every
    /// <see cref="CloakDebugConfig.HeroMeshRescanIntervalFrames"/> (default 4) instead of every frame,
    /// with a cheap material binding check each <c>LateUpdate</c> for changes outside tk2d.
    /// Pre-draw: <see cref="Camera.onPreRender"/> on the built-in render pipeline; on SRP,
    /// <see cref="RenderPipelineManager.beginCameraRendering"/> (registered only when a scriptable pipeline asset is set).
    /// Both run after LateUpdate so tk2d cannot restore vanilla materials later in the same frame (common on sprint / Witch dash).
    /// Sprites touched via <see cref="ApplyFromTk2dPipeline"/> register their <see cref="MeshRenderer"/> immediately so
    /// crest-specific attack subtrees tint even before the next periodic rescan.
    /// </summary>
    [DefaultExecutionOrder(32000)]
    [DisallowMultipleComponent]
    internal class CloakRecolor : MonoBehaviour
    {
        private static readonly List<CloakRecolor> ActiveInstances = new();
        /// <summary>Bit 1 = built-in <see cref="Camera.onPreRender"/>; bit 2 = SRP <see cref="RenderPipelineManager.beginCameraRendering"/>.</summary>
        private static byte _preDrawHookRegistration;
        private static int _lastPreDrawTintFrame = -1;

        private readonly CloakRendererRegistry _renderers = new();
        private readonly List<MeshRenderer> _meshScratch = new();
        private int _meshRescanCountdown;
        private bool _remote;
        private bool _meshCacheInvalid = true;

        /// <summary>
        /// Fast lookup of the active <see cref="CloakRecolor"/> enclosing <paramref name="t"/>, avoiding
        /// <c>GetComponentInParent&lt;CloakRecolor&gt;</c> component queries on unrelated scene objects.
        /// </summary>
        internal static CloakRecolor? TryFindEnclosing(Transform? t)
        {
            if (t == null || ActiveInstances.Count == 0)
                return null;

            for (var i = ActiveInstances.Count - 1; i >= 0; i--)
            {
                var inst = ActiveInstances[i];
                if (!inst)
                    continue;
                if (t.IsChildOf(inst.transform))
                    return inst;
            }

            return null;
        }

        /// <summary>
        /// Called from <see cref="CloakTk2dHarmonyPatcher"/> immediately after tk2d finishes updating
        /// this sprite (LateUpdate / Start / OnEnable).
        /// </summary>
        internal void ApplyFromTk2dPipeline(tk2dBaseSprite sprite)
        {
            var meshRenderer = sprite.GetComponent<MeshRenderer>();
            if (meshRenderer == null)
                return;

            if (_renderers.Owns(meshRenderer) || !IsUsernameMesh(meshRenderer, transform.Find(SsmpSceneNames.UsernameObjectName)))
                _renderers.Register(meshRenderer, sprite);
        }

        private void OnEnable()
        {
            _meshCacheInvalid = true;
            if (!ActiveInstances.Contains(this))
                ActiveInstances.Add(this);
            EnsurePreDrawTintHooks();
        }

        private void OnDisable()
        {
            // SSMP pools disabled bodies, including the component and its registry.
            _renderers.Dispose();
            if (_remote)
                _renderers.Configure(new CloakAppearance(CloakColor.Default, 1f));
            ActiveInstances.Remove(this);
            TeardownPreDrawTintHooksIfIdle();
        }

        private void OnDestroy()
        {
            ActiveInstances.Remove(this);
            TeardownPreDrawTintHooksIfIdle();
            _renderers.Dispose();
        }

        private static void EnsurePreDrawTintHooks()
        {
            if (_preDrawHookRegistration != 0)
                return;

            Camera.onPreRender += OnBuiltInCameraPreRender;
            _preDrawHookRegistration |= 1;

            if (GraphicsSettings.defaultRenderPipeline != null)
            {
                RenderPipelineManager.beginCameraRendering += OnSrpBeginCameraRendering;
                _preDrawHookRegistration |= 2;
            }
        }

        private static void TeardownPreDrawTintHooksIfIdle()
        {
            if (ActiveInstances.Count > 0 || _preDrawHookRegistration == 0)
                return;

            if ((_preDrawHookRegistration & 1) != 0)
                Camera.onPreRender -= OnBuiltInCameraPreRender;
            if ((_preDrawHookRegistration & 2) != 0)
                RenderPipelineManager.beginCameraRendering -= OnSrpBeginCameraRendering;
            _preDrawHookRegistration = 0;
        }

        private static void OnBuiltInCameraPreRender(Camera cam)
        {
            if (!IsGameplayCameraForPreDrawTint(cam))
                return;

            RunPreDrawTintPass();
        }

        private static void OnSrpBeginCameraRendering(ScriptableRenderContext _, Camera cam)
        {
            if (!IsGameplayCameraForPreDrawTint(cam))
                return;

            RunPreDrawTintPass();
        }

        /// <summary>
        /// Which cameras may drive the post–LateUpdate tint pass.
        /// When <see cref="Camera.main"/> is set (MainCamera tag), we use only that camera so UI or secondary cams
        /// do not each trigger redundant callbacks (work is still deduped per frame, but this avoids extra noise).
        /// When <see cref="Camera.main"/> is <c>null</c> — common in Silksong for long stretches — <b>every enabled
        /// camera</b> is eligible; that is normal for this game, not a degraded mode. Per-frame dedup in
        /// <see cref="RunPreDrawTintPass"/> runs the actual mesh work once per frame.
        /// </summary>
        private static bool IsGameplayCameraForPreDrawTint(Camera? cam)
        {
            if (cam == null || !cam.enabled)
                return false;

            var main = Camera.main;
            if (main != null)
                return ReferenceEquals(cam, main);

            return true;
        }

        private static void RunPreDrawTintPass()
        {
            var frame = Time.frameCount;
            if (frame == _lastPreDrawTintFrame)
                return;
            _lastPreDrawTintFrame = frame;

            for (var i = ActiveInstances.Count - 1; i >= 0; i--)
            {
                var recolor = ActiveInstances[i];
                if (!recolor)
                {
                    ActiveInstances.RemoveAt(i);
                    continue;
                }

                recolor._renderers.ApplyAll();
            }
        }

        private void LateUpdate()
        {
            _renderers.Prune();
            MaybeRefreshMeshCache();
            _renderers.ApplyAll();
        }

        private void Configure(CloakAppearance appearance)
        {
            _renderers.Configure(appearance);
            RebuildMeshCache();
            _renderers.ApplyAll();
        }

        private void MaybeRefreshMeshCache()
        {
            if (_meshCacheInvalid)
            {
                RebuildMeshCache();
                return;
            }

            if (--_meshRescanCountdown <= 0)
                RebuildMeshCache();
        }

        private void RebuildMeshCache()
        {
            _meshCacheInvalid = false;
            _meshRescanCountdown = Mathf.Max(1, CloakDebugConfig.HeroMeshRescanIntervalFrames);
            GetComponentsInChildren(true, _meshScratch);
            // SSMP PlayerManager.CreateUsername parents the label directly to the player.
            // Resolve it once per scan, including inactive labels. Object.name allocates
            // a managed string for every ancestor of every mesh on Unity Mono.
            var username = transform.Find(SsmpSceneNames.UsernameObjectName);
            _renderers.BeginScan();
            foreach (var renderer in _meshScratch)
            {
                if (renderer != null && !IsUsernameMesh(renderer, username))
                    _renderers.Register(renderer);
            }
            _renderers.EndScan();
            _meshScratch.Clear();
        }

        private static bool IsUsernameMesh(MeshRenderer renderer, Transform? username) =>
            username != null && renderer.transform.IsChildOf(username);

        public static CloakRecolor? AttachOrUpdate(
            GameObject? playerObject,
            CloakAppearance appearance, bool remote = false)
        {
            if (playerObject == null) return null;
            var comp = playerObject.GetComponent<CloakRecolor>();
            if (comp == null) comp = playerObject.AddComponent<CloakRecolor>();
            comp._remote = remote;
            comp.Configure(appearance);
            return comp;
        }
    }
}

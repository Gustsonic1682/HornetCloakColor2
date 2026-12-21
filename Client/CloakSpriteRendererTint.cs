using System;
using System.Collections.Generic;
using HarmonyLib;
using HornetCloakColor.Shared;
using UnityEngine;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Narrow SpriteRenderer support for standalone Texture2D animation frames that have masks
    /// under <c>CloakMasks/Texture2D/&lt;texture-or-sprite&gt;.png</c>.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    [DisallowMultipleComponent]
    internal sealed class CloakSpriteRendererTint : MonoBehaviour
    {
        private static readonly HashSet<CloakSpriteRendererTint> Instances = new();
        private static CloakColor _color = CloakColor.Default;

        private SpriteRenderer? _renderer;
        private Material? _originalMaterial;
        private Material? _clonedMaterial;
        private int _lastSpriteId;
        private int _lastMaterialId;
        private CloakColor _lastColor;
        private float _lastTextureSatBoost = float.NaN;
        private bool _applied;

        internal static void SetColor(CloakColor color)
        {
            _color = color;
            InvalidateAll();
        }

        internal static void InvalidateAll()
        {
            foreach (var inst in Instances)
            {
                if (inst != null) inst.ForceApply();
            }
        }

        /// <summary>
        /// Attach a lightweight watcher even if the current sprite has no mask. This is needed
        /// for SpriteRenderer animations whose first masked frame appears after scene load (Unity
        /// animations can update the native sprite without going through the C# property setter).
        /// No-mask states are memoized by sprite/material id, so watched static SpriteRenderers
        /// cost only a couple of integer comparisons per frame.
        /// </summary>
        internal static void Watch(SpriteRenderer renderer)
        {
            if (renderer == null) return;
            if (!IsLikelyMaskCandidate(renderer)) return;
            var comp = renderer.GetComponent<CloakSpriteRendererTint>();
            if (comp == null) comp = renderer.gameObject.AddComponent<CloakSpriteRendererTint>();
            comp.ForceApply();
        }

        /// <summary>
        /// Avoid attaching watchers to every inactive SpriteRenderer in the scene. A renderer is
        /// worth watching if the current frame already has a mask, or if its object/sprite/texture
        /// name points at one of the known standalone Texture2D-mask animation families.
        /// </summary>
        private static bool IsLikelyMaskCandidate(SpriteRenderer renderer)
        {
            // Check object/renderer names first: inactive animated SpriteRenderers (e.g. diving-bell grab)
            // can start with sprite == null and later swap frames natively without hitting the C# setter.
            if (ContainsKnownTexture2DMaskStem(renderer.name)
                || ContainsKnownTexture2DMaskStem(renderer.gameObject.name))
                return true;

            var sprite = renderer.sprite;
            if (sprite == null) return false;

            if (CloakMaskManager.TryGetTexture2DMask(sprite.texture, sprite.name, out _))
                return true;

            return ContainsKnownTexture2DMaskStem(sprite.name)
                   || (sprite.texture != null && ContainsKnownTexture2DMaskStem(sprite.texture.name));
        }

        /// <summary>
        /// True when <paramref name="value"/> contains any animation-family prefix derived from the
        /// mask PNGs shipped under <c>CloakMasks/Texture2D/</c> (frame digits stripped), so newly
        /// authored families (e.g. <c>witch_down_slash_follow_up</c>) are watched without code changes.
        /// </summary>
        private static bool ContainsKnownTexture2DMaskStem(string? value) =>
            CloakMaskManager.MatchesTexture2DFamily(value);

        private void Awake()
        {
            _renderer = GetComponent<SpriteRenderer>();
            Instances.Add(this);
        }

        private void OnEnable()
        {
            Instances.Add(this);
            ForceApply();
        }

        private void OnBecameVisible()
        {
            ForceApply();
        }

        private void OnDisable()
        {
            Instances.Remove(this);
            Restore();
        }

        private void OnDestroy()
        {
            Instances.Remove(this);
            Restore();
            if (_clonedMaterial != null)
            {
                Destroy(_clonedMaterial);
                _clonedMaterial = null;
            }
        }

        private void LateUpdate()
        {
            ApplyIfNeeded(force: false);
        }

        private void ForceApply()
        {
            _lastSpriteId = 0;
            _lastMaterialId = 0;
            ApplyIfNeeded(force: true);
        }

        private void ApplyIfNeeded(bool force)
        {
            _renderer ??= GetComponent<SpriteRenderer>();
            var renderer = _renderer;
            if (renderer == null || renderer.sprite == null) return;

            var sprite = renderer.sprite;
            var shared = renderer.sharedMaterial;
            if (shared == null) return;
            if (!shared.HasProperty(CloakShaderManager.MainTexId)) return;

            var spriteId = sprite.GetInstanceID();
            var materialId = shared.GetInstanceID();
            var satBoost = CloakMaterialApplier.GetTextureSaturationBoost();
            if (!force
                && _lastSpriteId == spriteId
                && _lastMaterialId == materialId
                && _lastColor.Equals(_color)
                && Mathf.Approximately(_lastTextureSatBoost, satBoost))
                return;

            if (_color.Equals(CloakColor.Default)
                || !CloakMaskManager.TryGetTexture2DMask(sprite.texture, sprite.name, out var mask))
            {
                Restore();
                var currentShared = renderer.sharedMaterial;
                _lastSpriteId = spriteId;
                _lastMaterialId = currentShared != null ? currentShared.GetInstanceID() : materialId;
                _lastColor = _color;
                return;
            }

            var shader = CloakShaderManager.Shader;
            if (shader == null) return;

            var sourceMat = ReferenceEquals(shared, _clonedMaterial) && _originalMaterial != null
                ? _originalMaterial
                : shared;
            _originalMaterial = sourceMat;

            if (_clonedMaterial == null)
            {
                _clonedMaterial = new Material(sourceMat)
                {
                    name = $"{sourceMat.name} (CloakSpriteRecolor)",
                };
            }

            var tex = sprite.texture;
            if (_clonedMaterial.shader != shader)
                _clonedMaterial.shader = shader;
            if (tex != null && _clonedMaterial.mainTexture != tex)
                _clonedMaterial.mainTexture = tex;

            CloakMaterialApplier.ApplyCloakShaderProperties(_clonedMaterial, _color, mask, satBoost);
            if (!ReferenceEquals(renderer.sharedMaterial, _clonedMaterial))
                renderer.sharedMaterial = _clonedMaterial;

            _lastSpriteId = spriteId;
            _lastMaterialId = _clonedMaterial.GetInstanceID();
            _lastColor = _color;
            _lastTextureSatBoost = satBoost;
            _applied = true;
        }

        private void Restore()
        {
            if (!_applied || _renderer == null) return;
            if (_originalMaterial != null && ReferenceEquals(_renderer.sharedMaterial, _clonedMaterial))
                _renderer.sharedMaterial = _originalMaterial;
            _applied = false;
        }
    }

    /// <summary>
    /// Hooks SpriteRenderer sprite changes so masked standalone Texture2D frames are tinted as
    /// soon as animation swaps to them.
    /// </summary>
    internal static class CloakSpriteRendererTintPatcher
    {
        private static bool _applied;

        internal static void Apply(Harmony harmony)
        {
            if (_applied) return;
            _applied = true;

            var setter = AccessTools.PropertySetter(typeof(SpriteRenderer), nameof(SpriteRenderer.sprite));
            if (setter == null)
            {
                Log.Warn("CloakSpriteRendererTintPatcher: SpriteRenderer.sprite setter not found; Texture2D SpriteRenderer tint disabled.");
                return;
            }

            harmony.Patch(
                setter,
                postfix: new HarmonyMethod(AccessTools.Method(typeof(CloakSpriteRendererTintPatcher), nameof(SpriteRenderer_SetSprite_Postfix))));
            Log.Info("Hooked SpriteRenderer.sprite setter for Texture2D mask tint.");
        }

        private static void SpriteRenderer_SetSprite_Postfix(SpriteRenderer __instance)
        {
            HarmonySafe.Run(
                () => CloakSpriteRendererTint.Watch(__instance),
                $"CloakSpriteRendererTintPatcher: postfix threw on '{__instance?.name ?? "(null)"}'");
        }
    }
}

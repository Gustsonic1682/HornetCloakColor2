using System;
using System.Collections.Generic;
using HornetCloakColor.Shared;
using UnityEngine;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Shared per-renderer "apply cloak shader / properties / vertex tint" logic. Used by
    /// both <see cref="CloakRecolor"/> (per-player hierarchy) and <see cref="CloakSceneScanner"/>
    /// (scene-wide mask pass).
    ///
    /// <para>
    /// Uses a caller-owned <see cref="CloakMaterialPool{TMat}"/> instead of <c>renderer.material</c>
    /// so tk2d animation atlas swaps (<c>atlas0 ↔ atlas1 ↔ atlas2 ↔ atlas3</c>) reuse pooled material
    /// clones instead of leaking a new native <see cref="Material"/> on every swap. Unmasked renderers
    /// and <see cref="CloakColor.Default"/> never clone materials and retain their vanilla shaders.
    /// </para>
    /// </summary>
    internal static class CloakMaterialApplier
    {
        private enum AppliedMode : byte
        {
            None = 0,
            CloakApplied,        // pooled cloak-shader clone bound + mask + tint pushed
            NoMaskRestored,      // useCloakShader=true but no mask on disk -> original vanilla sharedMaterial kept
            VanillaDefault,      // CloakColor.Default (#FFFFFF) -> original vanilla sharedMaterial kept
            VertexTinted,        // useCloakShader=false -> pooled vertex-tint clone bound
        }

        private readonly struct AppliedState
        {
            public readonly int SharedMatInstanceId;
            public readonly CloakColor Color;
            public readonly AppliedMode Mode;
            /// <summary>Last effective texture saturation boost when <see cref="AppliedMode.CloakApplied"/>.</summary>
            public readonly float TextureSaturationBoost;

            public AppliedState(int sharedMatInstanceId, CloakColor color, AppliedMode mode, float textureSaturationBoost = 0f)
            {
                SharedMatInstanceId = sharedMatInstanceId;
                Color = color;
                Mode = mode;
                TextureSaturationBoost = textureSaturationBoost;
            }
        }

        /// <summary>
        /// Per-renderer memoization: renderer.GetInstanceID() -> last applied state. The state's
        /// <c>SharedMatInstanceId</c> is the instance ID of <c>renderer.sharedMaterial</c> after we
        /// finished work; when tk2d swaps the renderer's material mid-animation the IDs diverge
        /// and we rerun the slow path (reusing the cached clone from <see cref="CloakMaterialPool{TMat}"/>).
        /// </summary>
        private static readonly Dictionary<int, AppliedState> AppliedByRenderer = new();
        private static readonly List<MeshRenderer> SubtreeInvalidateScratch = new();

        public static void InvalidateAll() => AppliedByRenderer.Clear();

        public static void InvalidateRenderer(MeshRenderer? renderer)
        {
            if (renderer == null) return;
            AppliedByRenderer.Remove(renderer.GetInstanceID());
        }

        public static void InvalidateSubtree(Transform? root)
        {
            if (root == null) return;
            SubtreeInvalidateScratch.Clear();
            root.GetComponentsInChildren(true, SubtreeInvalidateScratch);
            for (var i = 0; i < SubtreeInvalidateScratch.Count; i++)
            {
                var mr = SubtreeInvalidateScratch[i];
                if (mr != null)
                    InvalidateRenderer(mr);
            }
        }

        /// <summary>
        /// tk2d usually puts <see cref="tk2dBaseSprite"/> on the same GameObject as the <see cref="MeshRenderer"/>.
        /// Some attack prefabs put the mesh on one child and the sprite on the parent or a <b>sibling</b> child;
        /// <see cref="UnityEngine.Component.GetComponentInParent{T}"/> alone does not see siblings, so we walk the
        /// parent's other children here. Mask lookup needs that sprite's <see cref="tk2dBaseSprite.Collection"/>.
        /// </summary>
        internal static tk2dBaseSprite? ResolveTk2dSprite(MeshRenderer renderer)
        {
            if (renderer == null) return null;

            var t = renderer.transform;
            var c = t.GetComponent<tk2dBaseSprite>();
            if (c != null) return c;

            if (t.parent != null)
            {
                var onParent = t.parent.GetComponent<tk2dBaseSprite>();
                if (onParent != null) return onParent;

                for (var i = 0; i < t.parent.childCount; i++)
                {
                    var child = t.parent.GetChild(i);
                    if (child == t) continue;

                    c = child.GetComponent<tk2dBaseSprite>();
                    if (c != null) return c;
                }
            }

            return t.GetComponentInParent<tk2dBaseSprite>();
        }

        public static void Apply(
            MeshRenderer renderer,
            tk2dBaseSprite? sprite,
            CloakColor color,
            bool useCloakShader,
            CloakMaterialPool<Material> materialPool,
            float? textureSaturationBoostOverride = null)
        {
            if (renderer == null) return;

            var sharedCheck = renderer.sharedMaterial;
            if (sharedCheck == null) return;

            // Skip materials whose shader does not expose _MainTex (e.g. heat-effect FX,
            // custom shaders attached to in-scene effects). Touching mat.mainTexture below
            // would otherwise spam Unity errors.
            if (!sharedCheck.HasProperty(CloakShaderManager.MainTexId)) return;

            var rendererId = renderer.GetInstanceID();
            var sharedMatId = sharedCheck.GetInstanceID();
            var hasCloakShader = useCloakShader && CloakShaderManager.Shader != null;
            var effectiveSatBoost = textureSaturationBoostOverride ?? GetTextureSaturationBoost();

            // Fast path: same Material instance + same intent + same color -> nothing changed.
            if (AppliedByRenderer.TryGetValue(rendererId, out var prev)
                && prev.SharedMatInstanceId == sharedMatId)
            {
                if (color.Equals(CloakColor.Default))
                {
                    if (prev.Mode == AppliedMode.VanillaDefault)
                        return;
                }
                else if (hasCloakShader)
                {
                    if (prev.Mode == AppliedMode.CloakApplied
                        && prev.Color.Equals(color)
                        && Mathf.Approximately(prev.TextureSaturationBoost, effectiveSatBoost))
                        return;
                    if (prev.Mode == AppliedMode.NoMaskRestored)
                    {
                        var texEarly = sharedCheck.mainTexture;
                        var sprEarly = sprite ?? ResolveTk2dSprite(renderer);
                        var collName = sprEarly?.Collection != null ? sprEarly.Collection.name : null;
                        if (texEarly != null && CloakMaskManager.IsMaskConfirmedAbsentForBinding(texEarly, collName, sharedCheck.name))
                            return;
                    }
                }
                else if (prev.Mode == AppliedMode.VertexTinted && prev.Color.Equals(color))
                {
                    return;
                }
            }

            // Identify whether sharedCheck is already one of our pooled clones or a vanilla material.
            var isPooledClone = materialPool.TryGetSourceMaterial(sharedCheck, out var sourceMat);
            if (!isPooledClone || sourceMat == null)
                sourceMat = sharedCheck;

            // Default (#FFFFFF) = untinted: restore the original vanilla sharedMaterial with zero cloning
            // so vanilla ColorFlash features (BLACKTHREAD, CAN_LERP_AMBIENT, etc.) stay 100% intact.
            if (color.Equals(CloakColor.Default))
            {
                if (isPooledClone && sourceMat != null && !ReferenceEquals(renderer.sharedMaterial, sourceMat))
                    renderer.sharedMaterial = sourceMat;

                var restored = renderer.sharedMaterial;
                if (restored != null)
                    AppliedByRenderer[rendererId] = new AppliedState(restored.GetInstanceID(), CloakColor.Default, AppliedMode.VanillaDefault);
                return;
            }

            sprite ??= ResolveTk2dSprite(renderer);

            // Check texture & mask BEFORE creating or mutating any cloned material so unmasked
            // renderers (slash VFX, sparks, glows) never clone materials or break batching.
            var sourceTex = sourceMat.mainTexture;
            if (hasCloakShader && sourceTex == null)
            {
                AppliedByRenderer.Remove(rendererId);
                return;
            }

            Texture2D? mask = null;
            var hasMask = false;
            if (hasCloakShader)
            {
                var collectionName = sprite?.Collection != null ? sprite.Collection.name : null;
                hasMask = CloakMaskManager.TryGetMaskForMainTexture(sourceTex, collectionName, out mask, sourceMat.name);
            }

            var intent = CloakMaterialPool<Material>.DecideIntent(color, hasCloakShader, hasMask);
            AppliedMode finalMode;
            CloakColor finalColor = color;

            switch (intent)
            {
                case CloakApplyIntent.RestoreVanilla:
                {
                    if (isPooledClone && sourceMat != null && !ReferenceEquals(renderer.sharedMaterial, sourceMat))
                        renderer.sharedMaterial = sourceMat;
                    finalMode = AppliedMode.NoMaskRestored;
                    finalColor = default;
                    break;
                }

                case CloakApplyIntent.ApplyCloakShader:
                {
                    var cloakShader = CloakShaderManager.Shader!;
                    var maskId = mask != null ? mask.GetInstanceID() : 0;
                    var clone = materialPool.GetOrCreateClone(
                        sourceMat,
                        maskId,
                        CreateCloakMaterialClone,
                        IsMaterialAlive);

                    if (clone.shader != cloakShader)
                        clone.shader = cloakShader;

                    // Keep texture synced in case Patchwork/Stitchwork updated sourceMat.mainTexture.
                    if (sourceTex != null && clone.mainTexture != sourceTex)
                        clone.mainTexture = sourceTex;

                    ApplyCloakShaderProperties(clone, color, mask!, effectiveSatBoost);

                    if (!ReferenceEquals(renderer.sharedMaterial, clone))
                        renderer.sharedMaterial = clone;

                    finalMode = AppliedMode.CloakApplied;
                    break;
                }

                default:
                {
                    // Vertex tint fallback when no shader bundle is embedded.
                    const int vertexTintKey = -1;
                    var clone = materialPool.GetOrCreateClone(
                        sourceMat,
                        vertexTintKey,
                        CreateCloakMaterialClone,
                        IsMaterialAlive);

                    if (sourceMat.shader != null && clone.shader != sourceMat.shader)
                        clone.shader = sourceMat.shader;
                    if (sourceTex != null && clone.mainTexture != sourceTex)
                        clone.mainTexture = sourceTex;

                    ApplyVertexTint(clone, sprite, color);

                    if (!ReferenceEquals(renderer.sharedMaterial, clone))
                        renderer.sharedMaterial = clone;

                    finalMode = AppliedMode.VertexTinted;
                    break;
                }
            }

            var finalSharedMat = renderer.sharedMaterial;
            if (finalSharedMat != null)
            {
                var boost = finalMode == AppliedMode.CloakApplied ? effectiveSatBoost : 0f;
                AppliedByRenderer[rendererId] = new AppliedState(finalSharedMat.GetInstanceID(), finalColor, finalMode, boost);
            }
        }

        private static Material CreateCloakMaterialClone(Material source)
        {
            var clone = new Material(source)
            {
                // Preserve first token (e.g. "atlas0") so Patchwork MaterialSpritesheetStem keeps working.
                name = $"{source.name} (CloakRecolor)",
            };
            return clone;
        }

        internal static bool IsMaterialAlive(Material mat) => mat != null;

        internal static void DestroyMaterial(Material mat)
        {
            if (mat != null)
                UnityEngine.Object.Destroy(mat);
        }

        internal static void ApplyCloakShaderProperties(Material mat, CloakColor color, Texture2D mask, float satBoost)
        {
            // Keep sprite.vertex color as authored (attack flashes, tk2d animation). The fragment
            // shader multiplies by IN.color; stomping to white broke dash/hit presentation.

            if (color.Equals(CloakColor.Default))
            {
                mat.SetFloat(CloakShaderManager.StrengthId, 0f);
                mat.SetTexture(CloakShaderManager.CloakMaskTexId, mask);
                return;
            }

            color.ToHSV(out var h, out var s, out var v);
            mat.SetFloat(CloakShaderManager.TargetHueId, h);
            mat.SetFloat(CloakShaderManager.TargetSatId, ComputeShaderTargetSat(s, satBoost));
            mat.SetFloat(CloakShaderManager.TargetValId, Mathf.Lerp(0.6f, 1.4f, v));
            mat.SetFloat(CloakShaderManager.StrengthId, 1f);
            mat.SetTexture(CloakShaderManager.CloakMaskTexId, mask);
        }

        /// <summary>
        /// Reference HSV saturation of vanilla Hornet cloak art (~0.65). Colors at or above this
        /// saturation keep full <paramref name="satBoost"/>; pastels/muted picks (e.g. Ivory, Obsidian)
        /// scale smoothly down to 0 instead of snapping between 0 and full saturation.
        /// </summary>
        internal const float ReferenceCloakSaturation = 0.65f;

        internal static float ComputeShaderTargetSat(float colorSat, float satBoost)
        {
            if (colorSat <= 0.001f || satBoost <= 0f)
                return 0f;

            var normalizedSat = Math.Clamp(colorSat / ReferenceCloakSaturation, 0f, 1f);
            return Math.Clamp(normalizedSat * satBoost, 0f, 2f);
        }

        /// <summary>Clamped <see cref="CloakColorConfig.TextureSaturationBoost"/>; 1 when plugin/config is unavailable.</summary>
        internal static float GetTextureSaturationBoost()
        {
            var inst = HornetCloakColorPlugin.Instance;
            if (inst?.ColorConfig == null) return 1f;
            return Mathf.Clamp(inst.ColorConfig.TextureSaturationBoost.Value, 0f, 2f);
        }

        /// <summary>
        /// tk2d sets <see cref="Mesh.colors"/> from <c>sprite.color</c>. During some rebuild frames the
        /// mesh vertex count and existing color array can disagree; Unity then logs "Mesh.colors is out
        /// of bounds". Skip the sprite write in that state (material tint still applies where shaders use it).
        /// </summary>
        internal static bool Tk2dSpriteVertexColorsSafeToMutate(tk2dBaseSprite sprite)
        {
            if (sprite == null) return false;
            var mf = sprite.GetComponent<MeshFilter>();
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null) return false;
            var vc = mesh.vertexCount;
            if (vc <= 0) return false;
            var cols = mesh.colors;
            if (cols != null && cols.Length > 0 && cols.Length != vc)
                return false;
            return true;
        }

        private static void ApplyVertexTint(Material mat, tk2dBaseSprite? sprite, CloakColor color)
        {
            var unityColor = color.ToUnityColor();
            mat.color = unityColor;
            if (sprite != null && Tk2dSpriteVertexColorsSafeToMutate(sprite))
                sprite.color = unityColor;
        }
    }
}

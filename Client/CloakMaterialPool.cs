using System;
using System.Collections.Generic;
using HornetCloakColor.Shared;

namespace HornetCloakColor.Client
{
    internal enum CloakApplyIntent : byte
    {
        /// <summary>Restore the original vanilla sharedMaterial (e.g. Default/#FFFFFF or no mask on disk).</summary>
        RestoreVanilla = 0,
        /// <summary>Bind a pooled cloak-shader clone with HSV + mask properties.</summary>
        ApplyCloakShader,
        /// <summary>Bind a pooled vertex-tint clone (fallback when shader bundle is unavailable).</summary>
        ApplyVertexTint,
    }

    /// <summary>
    /// Pure, Unity-independent per-owner pool mapping <c>(sourceMaterial, maskKey)</c> to a reusable
    /// cloned material so tk2d animation atlas swaps (<c>atlas0 ↔ atlas1 ↔ atlas2 ↔ atlas3</c>) reuse
    /// existing clones instead of leaking a new native <c>Material</c> via <c>renderer.material</c> on
    /// every single swap.
    /// </summary>
    internal sealed class CloakMaterialPool<TMat> where TMat : class
    {
        private readonly struct PoolKey : IEquatable<PoolKey>
        {
            public readonly TMat Source;
            public readonly int MaskKey;

            public PoolKey(TMat source, int maskKey)
            {
                Source = source;
                MaskKey = maskKey;
            }

            public bool Equals(PoolKey other) =>
                ReferenceEquals(Source, other.Source) && MaskKey == other.MaskKey;

            public override bool Equals(object? obj) => obj is PoolKey other && Equals(other);

            public override int GetHashCode() =>
                unchecked((System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Source) * 397) ^ MaskKey);
        }

        private sealed class ReferenceComparer : IEqualityComparer<TMat>
        {
            public static readonly ReferenceComparer Instance = new();
            public bool Equals(TMat? x, TMat? y) => ReferenceEquals(x, y);
            public int GetHashCode(TMat obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

        private readonly Dictionary<PoolKey, TMat> _clonesByKey = new();
        private readonly Dictionary<TMat, TMat> _sourceByClone = new(ReferenceComparer.Instance);

        internal int Count => _clonesByKey.Count;

        /// <summary>
        /// Decides what material action to take before any material cloning happens.
        /// Default (<c>#FFFFFF</c>) always restores the original vanilla shader so untinted sprites
        /// retain full vanilla shader features (<c>BLACKTHREAD</c>, ambient tint, etc.) with zero clones.
        /// </summary>
        internal static CloakApplyIntent DecideIntent(CloakColor color, bool hasCloakShader, bool hasMask)
        {
            if (color.Equals(CloakColor.Default))
                return CloakApplyIntent.RestoreVanilla;

            if (hasCloakShader)
                return hasMask ? CloakApplyIntent.ApplyCloakShader : CloakApplyIntent.RestoreVanilla;

            return CloakApplyIntent.ApplyVertexTint;
        }

        /// <summary>
        /// If <paramref name="material"/> is a clone owned by this pool, returns its original vanilla
        /// source material and <c>true</c>.
        /// </summary>
        internal bool TryGetSourceMaterial(TMat material, out TMat source) =>
            _sourceByClone.TryGetValue(material, out source!);

        /// <summary>
        /// Returns an existing pooled clone for <paramref name="source"/> + <paramref name="maskKey"/>,
        /// or creates and registers one via <paramref name="createClone"/>.
        /// </summary>
        internal TMat GetOrCreateClone(
            TMat source,
            int maskKey,
            Func<TMat, TMat> createClone,
            Func<TMat, bool>? isAlive = null)
        {
            var key = new PoolKey(source, maskKey);
            if (_clonesByKey.TryGetValue(key, out var existing))
            {
                if (isAlive == null || isAlive(existing))
                    return existing;

                _clonesByKey.Remove(key);
                _sourceByClone.Remove(existing);
            }

            var clone = createClone(source);
            _clonesByKey[key] = clone;
            _sourceByClone[clone] = source;
            return clone;
        }

        /// <summary>
        /// Removes and destroys clones whose source material (or clone itself) is no longer alive.
        /// </summary>
        internal void PruneDead(Func<TMat, bool> isAlive, Action<TMat> destroy)
        {
            if (_clonesByKey.Count == 0)
                return;

            List<PoolKey>? deadKeys = null;
            foreach (var kvp in _clonesByKey)
            {
                if (!isAlive(kvp.Key.Source) || !isAlive(kvp.Value))
                    (deadKeys ??= new List<PoolKey>()).Add(kvp.Key);
            }

            if (deadKeys == null)
                return;

            for (var i = 0; i < deadKeys.Count; i++)
            {
                var key = deadKeys[i];
                if (_clonesByKey.TryGetValue(key, out var clone))
                {
                    _clonesByKey.Remove(key);
                    _sourceByClone.Remove(clone);
                    if (isAlive(clone))
                        destroy(clone);
                }
            }
        }

        /// <summary>Destroys every pooled clone and clears the pool.</summary>
        internal void DestroyAll(Action<TMat> destroy, Func<TMat, bool>? isAlive = null)
        {
            if (_clonesByKey.Count == 0)
                return;

            foreach (var clone in _clonesByKey.Values)
            {
                if (isAlive == null || isAlive(clone))
                    destroy(clone);
            }

            _clonesByKey.Clear();
            _sourceByClone.Clear();
        }
    }
}

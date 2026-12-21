using System;

namespace HornetCloakColor.Protocol
{
    /// <summary>
    /// Pure shader uniform math for <c>HornetCloakColor/CloakHueShift</c>.
    /// Keeps the existing shader uniform contract (<c>_TargetHue</c>, <c>_TargetSat</c>, <c>_TargetVal</c>)
    /// compatible with the embedded OS shader bundles while fixing dark/pastel value &amp; saturation curves.
    /// </summary>
    public static class ColorMath
    {
        /// <summary>Reference HSV saturation of vanilla Hornet cloak art (~0.65).</summary>
        public const float ReferenceCloakSaturation = 0.65f;

        /// <summary>
        /// Computes <c>_TargetSat</c> for the cloak shader: pastels/muted colors scale smoothly down to 0
        /// while vivid colors (>= <see cref="ReferenceCloakSaturation"/>) retain full <paramref name="satBoost"/>.
        /// </summary>
        public static float ComputeShaderTargetSat(float colorSat, float satBoost)
        {
            if (colorSat <= 0.001f || satBoost <= 0f)
                return 0f;

            var normalizedSat = Math.Clamp(colorSat / ReferenceCloakSaturation, 0f, 1f);
            return Math.Clamp(normalizedSat * satBoost, 0f, 2f);
        }

        /// <summary>
        /// Computes <c>_TargetVal</c> for the cloak shader.
        /// Uses a smooth power-shaped curve across [0.18, 1.38] so dark/black picks (#000000, Obsidian)
        /// actually darken instead of plateauing at 0.60, while midtones and highlights stay well-balanced.
        /// </summary>
        public static float ComputeShaderTargetVal(float colorVal)
        {
            var clamped = Math.Clamp(colorVal, 0f, 1f);
            // Smooth curve: v=0 -> 0.18 (deep charcoal/black keeping subtle folds), v=0.5 -> ~0.82, v=1.0 -> 1.38
            var shaped = (float)Math.Pow(clamped, 0.85);
            return 0.18f + (1.38f - 0.18f) * shaped;
        }
    }
}

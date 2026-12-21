using System;

namespace HornetCloakColor.Shared
{
    /// <summary>
    /// Pure, Unity-independent cloak appearance (RGB + texture saturation boost in centi-units 0-200).
    /// </summary>
    public readonly struct CloakNetAppearance : IEquatable<CloakNetAppearance>
    {
        public CloakColor Color { get; }
        /// <summary>Multiplier x 100, clamped 0-200 (100 = 1.0).</summary>
        public byte TextureSaturationCenti { get; }

        public CloakNetAppearance(CloakColor color, byte textureSaturationCenti)
        {
            Color = color;
            TextureSaturationCenti = textureSaturationCenti > 200 ? (byte)200 : textureSaturationCenti;
        }

        public static CloakNetAppearance Default => new(CloakColor.Default, 100);

        public float TextureSaturationMultiplier => TextureSaturationCenti / 100f;

        public static byte CentiFromMultiplier(float multiplier)
        {
            var rounded = (int)Math.Round(multiplier * 100f, MidpointRounding.ToEven);
            return (byte)Math.Clamp(rounded, 0, 200);
        }

        public bool Equals(CloakNetAppearance other) =>
            Color.Equals(other.Color) && TextureSaturationCenti == other.TextureSaturationCenti;

        public override bool Equals(object? obj) => obj is CloakNetAppearance other && Equals(other);
        public override int GetHashCode() => (Color.GetHashCode() * 397) ^ TextureSaturationCenti;

        public static bool operator ==(CloakNetAppearance a, CloakNetAppearance b) => a.Equals(b);
        public static bool operator !=(CloakNetAppearance a, CloakNetAppearance b) => !a.Equals(b);
    }
}

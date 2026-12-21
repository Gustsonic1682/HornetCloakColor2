using System;

namespace HornetCloakColor.Shared
{
    /// <summary>
    /// Dependency-free RGB wire representation used inside <c>HornetCloakColor.SSMP</c> server &amp;
    /// packet code so <see cref="Server.ServerAddon"/> can load and run standalone on a headless
    /// <c>SSMPServer</c> without <c>HornetCloakColor.dll</c>, BepInEx, or UnityEngine.
    /// </summary>
    internal readonly struct WireRgb : IEquatable<WireRgb>
    {
        public byte R { get; }
        public byte G { get; }
        public byte B { get; }

        public WireRgb(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }

        public static WireRgb Default => new(255, 255, 255);

        public bool Equals(WireRgb other) => R == other.R && G == other.G && B == other.B;
        public override bool Equals(object? obj) => obj is WireRgb other && Equals(other);
        public override int GetHashCode() => (R << 16) | (G << 8) | B;
        public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

        public static bool operator ==(WireRgb a, WireRgb b) => a.Equals(b);
        public static bool operator !=(WireRgb a, WireRgb b) => !a.Equals(b);
    }

    /// <summary>
    /// Dependency-free cloak appearance wire representation (RGB + texture saturation centi 0-200).
    /// </summary>
    internal readonly struct WireCloakAppearance : IEquatable<WireCloakAppearance>
    {
        public WireRgb Color { get; }
        public byte TextureSaturationCenti { get; }

        public WireCloakAppearance(WireRgb color, byte textureSaturationCenti)
        {
            Color = color;
            TextureSaturationCenti = textureSaturationCenti;
        }

        public static WireCloakAppearance Default => new(WireRgb.Default, 100);

        public bool Equals(WireCloakAppearance other) =>
            Color.Equals(other.Color) && TextureSaturationCenti == other.TextureSaturationCenti;

        public override bool Equals(object? obj) => obj is WireCloakAppearance other && Equals(other);
        public override int GetHashCode() => (Color.GetHashCode() * 397) ^ TextureSaturationCenti;

        public static bool operator ==(WireCloakAppearance a, WireCloakAppearance b) => a.Equals(b);
        public static bool operator !=(WireCloakAppearance a, WireCloakAppearance b) => !a.Equals(b);
    }
}

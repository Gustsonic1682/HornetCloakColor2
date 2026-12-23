using HornetCloakColor.Shared;

namespace HornetCloakColor.Client
{
    // Resolve config once per appearance change. Network quantization stays at the SSMP boundary.
    internal readonly struct CloakAppearance
    {
        internal readonly CloakColor Color;
        internal readonly float Saturation;
        internal bool IsVanilla => Color.Equals(CloakColor.Default);

        internal CloakAppearance(CloakColor color, float saturation)
        {
            Color = color;
            Saturation = System.Math.Clamp(saturation, 0f, 2f);
        }

        internal static CloakAppearance FromNetwork(CloakNetAppearance appearance) =>
            new(appearance.Color, appearance.TextureSaturationMultiplier);
    }
}

using HornetCloakColor.Shared;
using UnityEngine;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Unity <see cref="Color"/> conversions for pure <see cref="CloakColor"/> values from
    /// <c>HornetCloakColor.Protocol</c>.
    /// </summary>
    public static class CloakColorUnityExtensions
    {
        public static Color ToUnityColor(this CloakColor color) =>
            new(color.R / 255f, color.G / 255f, color.B / 255f, 1f);

        public static CloakColor ToCloakColor(this Color color) =>
            new(
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255));
    }
}

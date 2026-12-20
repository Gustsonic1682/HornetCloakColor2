using SSMP.Game;
using UnityEngine;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Mirrors <see cref="SSMP.Game.Client.PlayerManager"/> name colors so we can restore vanilla
    /// team tints when a player turns off custom username sync (white / removed).
    /// Delegates to <see cref="UsernameVanillaTintTable"/> so team RGB values live in one place.
    /// </summary>
    internal static class SsmpUsernameVanillaColors
    {
        internal static void ApplyTeamColor(Component? textMeshObject, Team team) =>
            UsernameVanillaTintTable.Apply(textMeshObject, (int)team);
    }
}

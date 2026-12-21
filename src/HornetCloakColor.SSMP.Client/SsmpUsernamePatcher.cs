using System;
using System.Reflection;
using HarmonyLib;
using HornetCloakColor.Client;
using HornetCloakColor.Interop;
using HornetCloakColor.Protocol;
using SSMP.Api.Client;
using SSMP.Game;
using UnityEngine;

namespace HornetCloakColor.SSMP.Client
{
    /// <summary>
    /// Hooks SSMP's internal <c>PlayerManager.ChangeNameColor</c> so custom username colors layer cleanly
    /// over SSMP's vanilla team / white colors while respecting server rules and third-party interop.
    /// </summary>
    internal static class SsmpUsernamePatcher
    {
        private const string HarmonyId = "hornet.cloak.color.ssmp.usernametint";

        private static ICloakRuntimeHost? _host;
        private static ClientAddon? _addon;
        private static bool _applied;

        internal static bool IsActive => _applied;

        internal static void Apply(ICloakRuntimeHost host, ClientAddon addon)
        {
            if (_applied) return;
            _host = host;
            _addon = addon;

            var ssmpAsm = typeof(IClientApi).Assembly;
            var playerManagerType = ssmpAsm.GetType("SSMP.Game.Client.PlayerManager", throwOnError: false);
            if (playerManagerType == null)
            {
                host.LogWarn("SsmpUsernamePatcher: SSMP.Game.Client.PlayerManager not found — username tint disabled.");
                return;
            }

            MethodInfo? method = null;
            foreach (var mi in AccessTools.GetDeclaredMethods(playerManagerType))
            {
                if (mi.Name == "ChangeNameColor" && mi.GetParameters().Length == 2)
                {
                    method = mi;
                    break;
                }
            }

            if (method == null)
            {
                host.LogWarn("SsmpUsernamePatcher: PlayerManager.ChangeNameColor not found — username tint disabled.");
                return;
            }

            try
            {
                var harmony = new Harmony(HarmonyId);
                harmony.Patch(
                    method,
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(SsmpUsernamePatcher), nameof(ChangeNameColor_Postfix))));
                _applied = true;
            }
            catch (Exception ex)
            {
                host.LogWarn($"SsmpUsernamePatcher: failed to patch ChangeNameColor: {ex.Message}");
            }
        }

        /// <summary>
        /// Uses <c>object</c> for the TMPro parameter so the Harmony postfix binds regardless of
        /// whether SSMP references <c>TMProOld.TextMeshPro</c> or <c>TMPro.TextMeshPro</c>.
        /// </summary>
        private static void ChangeNameColor_Postfix(object textMeshObject, Team team)
        {
            try
            {
                if (_host == null || _addon == null) return;
                if (textMeshObject is not Component comp || comp == null) return;

                var teamOrdinal = (int)team;
                var hero = HeroController.SilentInstance;
                if (hero != null && comp.transform.IsChildOf(hero.transform))
                {
                    ApplyLocalUsername(_host, _addon, comp, teamOrdinal);
                    return;
                }

                if (_addon.TryResolveRemotePlayerId(comp.transform, out var playerId))
                    ApplyRemoteUsername(_host, _addon, comp, playerId, teamOrdinal);
            }
            catch (Exception ex)
            {
                _host?.LogWarn($"SsmpUsernamePatcher postfix: {ex.Message}");
            }
        }

        internal static void RefreshLocalHeroUsername(ICloakRuntimeHost host, ClientAddon addon)
        {
            if (!_applied) return;
            var hero = HeroController.SilentInstance;
            if (hero == null) return;

            var tmp = host.FindUsernameTmpUnder(hero.gameObject);
            if (tmp == null) return;

            var teamOrdinal = addon.LocalPlayerTeamOrdinal;
            host.SetUsernameTmpColor(tmp, ColorPresetCatalog.GetVanillaTeamColor(teamOrdinal).ToUnityColor());
            ApplyLocalUsername(host, addon, tmp, teamOrdinal);
        }

        internal static void ApplyLocalUsername(
            ICloakRuntimeHost host,
            ClientAddon addon,
            Component tmp,
            int teamOrdinal)
        {
            if (host.IsLocalUsernameTintDisabled) return;
            if (!ShouldUseCustomUsernameTint(teamOrdinal, addon.TeamsEnabled, addon.ServerCustomUsernameOverridesTeam))
                return;

            var proposed = host.GetLocalUsernameRgb().ToUnityColor();
            var ctx = new UsernameTintContext(
                true,
                0,
                teamOrdinal,
                addon.TeamsEnabled,
                addon.ServerCustomUsernameOverridesTeam,
                proposed);
            var interop = host.InvokeLocalUsernameInterop(ctx);
            host.SetUsernameTmpColor(tmp, interop ?? proposed);
        }

        internal static void ApplyRemoteUsername(
            ICloakRuntimeHost host,
            ClientAddon addon,
            Component tmp,
            ushort playerId,
            int teamOrdinal)
        {
            var remote = addon.GetRemoteUsernameTintOrNull(playerId);
            if (remote == null) return;
            if (!ShouldUseCustomUsernameTint(teamOrdinal, addon.TeamsEnabled, addon.ServerCustomUsernameOverridesTeam))
                return;

            var proposed = remote.Value.ToUnityColor();
            var ctx = new UsernameTintContext(
                false,
                playerId,
                teamOrdinal,
                addon.TeamsEnabled,
                addon.ServerCustomUsernameOverridesTeam,
                proposed);
            var interop = host.InvokeRemoteUsernameInterop(ctx);
            host.SetUsernameTmpColor(tmp, interop ?? proposed);
        }

        internal static bool ShouldUseCustomUsernameTint(
            int teamOrdinal,
            bool teamsEnabled,
            bool serverAllowsCustomOverTeam) =>
            !teamsEnabled || teamOrdinal == 0 || serverAllowsCustomOverTeam;
    }
}

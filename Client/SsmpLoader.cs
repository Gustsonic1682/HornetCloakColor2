using System;
using System.IO;
using System.Reflection;
using BepInEx.Bootstrap;
using HornetCloakColor.Shared;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Loads <c>HornetCloakColor.SSMP.Client.dll</c> ONLY when SSMP is present in BepInEx.
    /// Because <c>HornetCloakColor.SSMP.Client.dll</c> is a plain library (not a <c>BaseUnityPlugin</c>),
    /// solo players without SSMP experience zero BepInEx dependency warnings or errors.
    /// </summary>
    internal static class SsmpLoader
    {
        internal const string SsmpGuid = "ssmp";
        private const string ServerDllName = "HornetCloakColor.SSMP.Server.dll";
        private const string ClientDllName = "HornetCloakColor.SSMP.Client.dll";
        private const string IntegrationTypeName = "HornetCloakColor.SSMP.Client.SsmpClientIntegration";

        internal static bool IsSsmpInstalled => Chainloader.PluginInfos.ContainsKey(SsmpGuid);

        internal static ISsmpIntegration? TryLoad(ICloakRuntimeHost host)
        {
            if (!IsSsmpInstalled)
                return null;

            var pluginDir = Path.GetDirectoryName(typeof(SsmpLoader).Assembly.Location);
            if (string.IsNullOrEmpty(pluginDir))
                return null;

            var clientPath = Path.Combine(pluginDir, ClientDllName);
            if (!File.Exists(clientPath))
            {
                Log.Warn($"SSMP is installed, but {ClientDllName} was not found at '{clientPath}'. Multiplayer sync disabled.");
                return null;
            }

            try
            {
                // Pre-load the standalone server addon assembly from the same plugin directory so Mono resolves it cleanly.
                var serverPath = Path.Combine(pluginDir, ServerDllName);
                if (File.Exists(serverPath))
                    Assembly.LoadFrom(serverPath);

                var clientAsm = Assembly.LoadFrom(clientPath);
                var integrationType = clientAsm.GetType(IntegrationTypeName, throwOnError: false);
                if (integrationType == null)
                {
                    Log.Warn($"{ClientDllName} does not contain '{IntegrationTypeName}'. Multiplayer sync disabled.");
                    return null;
                }

                if (Activator.CreateInstance(integrationType) is not ISsmpIntegration integration)
                {
                    Log.Warn($"'{IntegrationTypeName}' does not implement {nameof(ISsmpIntegration)}.");
                    return null;
                }

                integration.Initialize(host);
                return integration;
            }
            catch (Exception ex)
            {
                Log.Warn($"Failed to initialize SSMP integration: {ex}");
                return null;
            }
        }
    }
}

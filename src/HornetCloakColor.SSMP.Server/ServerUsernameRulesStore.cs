using System;
using System.IO;
using System.Text.RegularExpressions;

namespace HornetCloakColor.SSMP.Server
{
    /// <summary>
    /// Optional JSON next to <c>HornetCloakColor.SSMP.Server.dll</c> so standalone <c>SSMPServer</c>
    /// hosts can configure username team-color override rules without BepInEx.
    /// </summary>
    internal static class ServerUsernameRulesStore
    {
        private const string FileName = "HornetCloakColor.server.json";

        internal static bool LoadCustomUsernameColorsOverrideTeamColors()
        {
            try
            {
                var dir = Path.GetDirectoryName(typeof(ServerAddon).Assembly.Location);
                if (string.IsNullOrEmpty(dir)) return false;

                var path = Path.Combine(dir, FileName);
                if (!File.Exists(path)) return false;

                var text = File.ReadAllText(path);
                var m = Regex.Match(
                    text,
                    @"""customUsernameColorsOverrideTeamColors""\s*:\s*(true|false)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                return m.Success && string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }
}

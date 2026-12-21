using System;
using System.IO;
using System.Text;

namespace HornetCloakColor.Protocol
{
    /// <summary>
    /// Filesystem-safe folder and file stems for mask PNGs (<c>CloakMasks/&lt;collection&gt;/&lt;atlas&gt;.png</c>).
    /// </summary>
    public static class CloakDiskNames
    {
        public const string NoCollectionFolder = "_NoCollection";

        public static string CollectionFolder(string? tk2dCollectionName) =>
            string.IsNullOrWhiteSpace(tk2dCollectionName) ? NoCollectionFolder : SanitizeFileStem(tk2dCollectionName);

        /// <summary>
        /// Compatibility alias: SSMP remote bodies report <c>Player Prefab</c> while gameplay masks live under <c>Knight/</c>.
        /// </summary>
        public static string? MaskCollectionNameForLookup(string? tk2dCollectionName)
        {
            if (string.Equals(tk2dCollectionName, "Player Prefab", StringComparison.OrdinalIgnoreCase))
                return "Knight";

            return tk2dCollectionName;
        }

        /// <summary>
        /// First token of a tk2d material name (<c>atlas0 (Instance)</c> -&gt; <c>atlas0</c>).
        /// Patchwork and Stitchwork preserve this material stem even when replacing <c>mainTexture.name</c>.
        /// </summary>
        public static string? MaterialSpritesheetStem(string? materialName)
        {
            if (string.IsNullOrWhiteSpace(materialName))
                return null;

            var token = materialName.Trim();
            var space = token.IndexOf(' ');
            if (space == 0)
                return null;
            if (space > 0)
                token = token.Substring(0, space);

            if (token.Length == 0 || token == "(Instance)" || token == "(Clone)")
                return null;

            return SanitizeFileStem(token);
        }

        public static string SanitizeFileStem(string? name)
        {
            if (string.IsNullOrEmpty(name)) return "tex";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(Math.Max(name.Length, 4));
            foreach (var ch in name)
            {
                if (Array.IndexOf(invalid, ch) >= 0 || ch < 32)
                    sb.Append('_');
                else
                    sb.Append(ch);
            }

            var s = sb.ToString();
            if (s.Length == 0 || s == "." || s == "..")
                return "tex";
            return s;
        }
    }
}

using System;
using BepInEx.Configuration;
using HornetCloakColor.Shared;
using Silksong.ModMenu.Elements;
using Silksong.ModMenu.Plugin;
using UnityEngine;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Standard BepInEx ConfigurationManager tag read by <c>Silksong.ModMenu</c> (1.0.0+)
    /// to sort config entries in <see cref="ConfigEntryFactory"/> instead of alphabetically.
    /// Note: <c>Silksong.ModMenu.Plugin.ConfigEntryFactory.CompareElements</c> sorts <see cref="Order"/>
    /// in ascending order (smaller numbers appear first).
    /// </summary>
    internal sealed class ConfigurationManagerAttributes
    {
        public int? Order;
        public bool? Browsable;
    }

    /// <summary>
    /// Renders a <see cref="Silksong.ModMenu.Elements.ColorInput"/> (with live preview swatch and hex
    /// validation) backed by a backwards-compatible <see cref="ConfigEntry{T}"/> of <see cref="string"/>
    /// (<c>#RRGGBB</c>, <c>RRGGBB</c>, or <c>r,g,b</c> on disk).
    /// </summary>
    internal static class HexColorModMenuElement
    {
        internal const string ModMenuHexDescription =
            "6-digit hex color (RRGGBB). Used when preset is Custom.";

        internal static bool TryCreateElement(ConfigEntryBase entry, out MenuElement menuElement)
        {
            menuElement = null!;
            if (entry is not ConfigEntry<string> stringEntry)
                return false;

            var input = new ColorInput(entry.LabelName(), ModMenuHexDescription)
            {
                Format = ColorInput.InputFormat.RGB,
            };

            var initial = CloakColor.TryParse(stringEntry.Value, out var parsed)
                ? parsed
                : CloakColor.Default;
            input.Value = initial.ToUnityColor();

            void PushInputToConfig(Color c)
            {
                if (!input.TextModel.IsTextValid)
                    return;

                var hex = c.ToCloakColor().ToString();
                if (!string.Equals(stringEntry.Value, hex, StringComparison.OrdinalIgnoreCase))
                    stringEntry.Value = hex;
            }

            void OnEntryChanged(object? _, SettingChangedEventArgs e)
            {
                if (e.ChangedSetting != stringEntry)
                    return;
                if (!CloakColor.TryParse(stringEntry.Value, out var updated))
                    return;

                var unityColor = updated.ToUnityColor();
                if (input.Value != unityColor)
                    input.Value = unityColor;
            }

            input.OnValueChanged += PushInputToConfig;
            stringEntry.ConfigFile.SettingChanged += OnEntryChanged;
            input.OnDispose += () =>
            {
                input.OnValueChanged -= PushInputToConfig;
                stringEntry.ConfigFile.SettingChanged -= OnEntryChanged;
            };

            menuElement = input;
            return true;
        }
    }
}

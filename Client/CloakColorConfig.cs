using System;
using BepInEx.Configuration;
using HornetCloakColor.Interop;
using HornetCloakColor.Protocol;
using HornetCloakColor.Shared;
using Silksong.ModMenu.Plugin;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// BepInEx configuration for the local player's cloak color.
    /// Editing <see cref="CustomHex"/> while another preset is active automatically switches
    /// <see cref="PresetChoice"/> to <see cref="CloakPreset.Custom"/> so changes take effect immediately.
    /// </summary>
    internal class CloakColorConfig
    {
        private bool _suppressNotification;
        private CloakColor _lastParsedCustomColor;

        public ConfigEntry<CloakPreset> PresetChoice { get; }
        public ConfigEntry<string> CustomHex { get; }
        /// <summary>Shader <c>_TargetSat</c> for non-grey cloak colors; scales texel saturation before hue tint.</summary>
        public ConfigEntry<float> TextureSaturationBoost { get; }

        /// <summary>Fires when the effective cloak color changes.</summary>
        public event Action<CloakColor>? ColorChanged;

        public CloakColorConfig(ConfigFile config)
        {
            PresetChoice = config.Bind(
                "Appearance",
                "Cloak Color Preset",
                CloakPreset.Default,
                new ConfigDescription(
                    "Choose 'Custom' for your own hex.",
                    null,
                    new ConfigurationManagerAttributes { Order = 1 }));

            CustomHex = config.Bind(
                "Appearance",
                "Custom Cloak Color",
                ColorPresetCatalog.DefaultCustom.ToString(),
                new ConfigDescription(
                    "Custom cloak color used when preset is set to 'Custom'. Accepts #RRGGBB, RRGGBB, or 'r,g,b' (0-255 each).",
                    null,
                    new ConfigurationManagerAttributes { Order = 2 },
                    (ConfigEntryFactory.MenuElementGenerator)HexColorModMenuElement.TryCreateElement));

            TextureSaturationBoost = config.Bind(
                "Appearance",
                CloakTextureSaturationModMenuElement.ConfigKey,
                1f,
                new ConfigDescription(
                    "Multiplies each masked pixel's saturation after the hue shift (1 = unchanged). " +
                    "Values above 1 punch up washed-out cloak art. This is not the same as your hex's HSV saturation " +
                    "(e.g. #00FF00 is already fully saturated as a color pick).",
                    new AcceptableValueRange<float>(0f, 2f),
                    new ConfigurationManagerAttributes { Order = 3 },
                    (ConfigEntryFactory.MenuElementGenerator)CloakTextureSaturationModMenuElement.TryCreateElement));

            _lastParsedCustomColor = CloakColor.TryParse(CustomHex.Value, out var initialCustom)
                ? initialCustom
                : ColorPresetCatalog.DefaultCustom;

            PresetChoice.SettingChanged += (_, _) => RaiseIfNotSuppressed();
            CustomHex.SettingChanged += (_, _) =>
            {
                if (CloakColor.TryParse(CustomHex.Value, out var parsed) && !parsed.Equals(_lastParsedCustomColor))
                {
                    _lastParsedCustomColor = parsed;
                    if (PresetChoice.Value != CloakPreset.Custom)
                    {
                        _suppressNotification = true;
                        try
                        {
                            PresetChoice.Value = CloakPreset.Custom;
                        }
                        finally
                        {
                            _suppressNotification = false;
                        }
                    }
                }

                RaiseIfNotSuppressed();
            };
            TextureSaturationBoost.SettingChanged += (_, _) => RaiseIfNotSuppressed();
        }

        private void RaiseIfNotSuppressed()
        {
            if (!_suppressNotification)
                ColorChanged?.Invoke(EffectiveColor);
        }

        public CloakColor CurrentColor => ColorPresetCatalog.ResolveCloak(PresetChoice.Value, CustomHex.Value);

        public CloakColor EffectiveColor => HornetCloakColorInterop.ApplyCloakColorModifiers(CurrentColor);
    }
}

using System;
using BepInEx.Configuration;
using HornetCloakColor.Shared;
using Silksong.ModMenu.Plugin;

namespace HornetCloakColor.Client
{
    /// <summary>Username tint preset list mirrors <see cref="CloakColorConfig.Preset"/> plus off/match-cloak.</summary>
    internal enum UsernameColorPreset
    {
        Disabled,
        MatchCloak,
        Custom,
        Default,
        Crimson,
        Scarlet,
        Amber,
        Gold,
        Emerald,
        Teal,
        Azure,
        Royal,
        Violet,
        Magenta,
        Obsidian,
        Ivory,
    }

    /// <summary>SSMP multiplayer name tint (separate RGB from cloak).</summary>
    internal class UsernameColorConfig
    {
        private static readonly CloakColor DefaultCustom = new CloakColor(200, 60, 60);

        public ConfigEntry<UsernameColorPreset> PresetChoice { get; }
        public ConfigEntry<string> CustomHex { get; }

        public event Action? UsernameTintChanged;

        public UsernameColorConfig(ConfigFile config)
        {
            PresetChoice = config.Bind(
                "Multiplayer Username",
                "Username Color Preset",
                UsernameColorPreset.Disabled,
                new ConfigDescription(
                    "Off / match cloak / same presets as cloak / custom hex.",
                    null,
                    new ConfigurationManagerAttributes { Order = 4 }));

            CustomHex = config.Bind(
                "Multiplayer Username",
                "Custom Username Color",
                DefaultCustom.ToString(),
                new ConfigDescription(
                    "Only used when preset is Custom. #RRGGBB, RRGGBB, or r,g,b.",
                    null,
                    new ConfigurationManagerAttributes { Order = 5 },
                    (ConfigEntryFactory.MenuElementGenerator)HexColorModMenuElement.TryCreateElement));

            PresetChoice.SettingChanged += (_, _) => UsernameTintChanged?.Invoke();
            CustomHex.SettingChanged += (_, _) => UsernameTintChanged?.Invoke();
        }

        internal bool IsDisabled => PresetChoice.Value == UsernameColorPreset.Disabled;

        internal CloakColor ResolveRgb(CloakColorConfig cloakConfig) =>
            ResolveRgb(PresetChoice.Value, CustomHex.Value, cloakConfig.EffectiveColor);

        internal static CloakColor ResolveRgb(
            UsernameColorPreset preset,
            string customHex,
            CloakColor effectiveCloakColor) =>
            preset switch
            {
                UsernameColorPreset.Disabled => CloakColor.Default,
                UsernameColorPreset.MatchCloak => effectiveCloakColor,
                _ => CloakColorConfig.ResolvePresetColor(
                    (CloakColorConfig.Preset)((int)preset - (int)UsernameColorPreset.Custom),
                    customHex),
            };
    }
}

using System;
using HornetCloakColor.Client;
using HornetCloakColor.Interop;
using HornetCloakColor.Shared;
using UnityEngine;
using Xunit;

namespace HornetCloakColor.Tests
{
    public class CloakCoreTests
    {
        [Theory]
        [InlineData("#FF0080", 255, 0, 128)]
        [InlineData("00ffaa", 0, 255, 170)]
        [InlineData("  #123456  ", 0x12, 0x34, 0x56)]
        [InlineData("10, 20, 30", 10, 20, 30)]
        [InlineData("0,0,0", 0, 0, 0)]
        [InlineData("255,255,255", 255, 255, 255)]
        public void CloakColor_TryParse_ValidInputs(string input, byte r, byte g, byte b)
        {
            Assert.True(CloakColor.TryParse(input, out var color));
            Assert.Equal(new CloakColor(r, g, b), color);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("#FFF")]
        [InlineData("#GGGGGG")]
        [InlineData("256,0,0")]
        [InlineData("1,2")]
        [InlineData("not-a-color")]
        public void CloakColor_TryParse_InvalidInputsReturnFalse(string input)
        {
            Assert.False(CloakColor.TryParse(input, out var color));
            Assert.Equal(CloakColor.Default, color);
        }

        [Fact]
        public void CloakColor_FormattingAndHsv()
        {
            var c = new CloakColor(64, 148, 230);
            Assert.Equal("#4094E6", c.ToString());

            c.ToHSV(out var h, out var s, out var v);
            Assert.InRange(h, 0.55f, 0.62f);
            Assert.InRange(s, 0.70f, 0.75f);
            Assert.InRange(v, 0.88f, 0.92f);

            // Pure black / white / grey
            new CloakColor(0, 0, 0).ToHSV(out var bh, out var bs, out var bv);
            Assert.Equal(0f, bh);
            Assert.Equal(0f, bs);
            Assert.Equal(0f, bv);

            CloakColor.Default.ToHSV(out var wh, out var ws, out var wv);
            Assert.Equal(0f, wh);
            Assert.Equal(0f, ws);
            Assert.Equal(1f, wv);

            // Pure red / green / blue hue anchors
            new CloakColor(255, 0, 0).ToHSV(out var rh, out var rs, out var rv);
            Assert.Equal(0f, rh, precision: 4);
            Assert.Equal(1f, rs, precision: 4);
            Assert.Equal(1f, rv, precision: 4);

            new CloakColor(0, 255, 0).ToHSV(out var gh, out _, out _);
            Assert.Equal(1f / 3f, gh, precision: 4);

            new CloakColor(0, 0, 255).ToHSV(out var blh, out _, out _);
            Assert.Equal(2f / 3f, blh, precision: 4);
        }

        [Fact]
        public void CloakNetAppearance_ClampsMultiplierTo0Through200()
        {
            Assert.Equal((byte)0, CloakNetAppearance.CentiFromMultiplier(-1f));
            Assert.Equal((byte)100, CloakNetAppearance.CentiFromMultiplier(1f));
            Assert.Equal((byte)155, CloakNetAppearance.CentiFromMultiplier(1.55f));
            Assert.Equal((byte)200, CloakNetAppearance.CentiFromMultiplier(5f));

            var a = new CloakNetAppearance(new CloakColor(10, 20, 30), 125);
            Assert.Equal(1.25f, a.TextureSaturationMultiplier, precision: 3);
        }

        [Fact]
        public void ComputeShaderTargetSat_ScalesPastelsSmoothlyAndPreservesVividColors()
        {
            // Pure grey -> 0 saturation
            Assert.Equal(0f, CloakMaterialApplier.ComputeShaderTargetSat(0f, 1f));
            Assert.Equal(0f, CloakMaterialApplier.ComputeShaderTargetSat(0.0005f, 1.5f));

            // Zero boost -> 0 saturation
            Assert.Equal(0f, CloakMaterialApplier.ComputeShaderTargetSat(0.8f, 0f));

            // Vivid colors (>= ReferenceCloakSaturation) preserve full satBoost
            Assert.Equal(1f, CloakMaterialApplier.ComputeShaderTargetSat(0.75f, 1f), precision: 4);
            Assert.Equal(1.6f, CloakMaterialApplier.ComputeShaderTargetSat(1.0f, 1.6f), precision: 4);

            // Ivory (~0.146) and Obsidian (~0.273) scale down smoothly instead of snapping to 1.0
            CloakColorConfig.ResolvePresetColor(CloakColorConfig.Preset.Ivory, "").ToHSV(out _, out var ivoryS, out _);
            CloakColorConfig.ResolvePresetColor(CloakColorConfig.Preset.Obsidian, "").ToHSV(out _, out var obsidianS, out _);
            var ivoryTarget = CloakMaterialApplier.ComputeShaderTargetSat(ivoryS, 1f);
            var obsidianTarget = CloakMaterialApplier.ComputeShaderTargetSat(obsidianS, 1f);

            Assert.InRange(ivoryTarget, 0.15f, 0.30f);
            Assert.InRange(obsidianTarget, 0.35f, 0.50f);
            Assert.True(ivoryTarget < obsidianTarget);
        }

        [Fact]
        public void UsernameColorConfig_MatchesAllCloakPresets()
        {
            var cloak = new CloakColor(12, 34, 56);
            Assert.Equal(CloakColor.Default, UsernameColorConfig.ResolveRgb(UsernameColorPreset.Disabled, "#FF0000", cloak));
            Assert.Equal(cloak, UsernameColorConfig.ResolveRgb(UsernameColorPreset.MatchCloak, "#FF0000", cloak));
            Assert.Equal(new CloakColor(0x11, 0x22, 0x33), UsernameColorConfig.ResolveRgb(UsernameColorPreset.Custom, "#112233", cloak));

            foreach (CloakColorConfig.Preset p in Enum.GetValues(typeof(CloakColorConfig.Preset)))
            {
                if (p == CloakColorConfig.Preset.Custom) continue;
                var usernamePreset = (UsernameColorPreset)((int)p + (int)UsernameColorPreset.Custom);
                Assert.Equal(p.ToString(), usernamePreset.ToString());
                Assert.Equal(
                    CloakColorConfig.ResolvePresetColor(p, ""),
                    UsernameColorConfig.ResolveRgb(usernamePreset, "", cloak));
            }
        }

        [Fact]
        public void CloakDiskNames_HandlesAliasesPatchworkMaterialsAndSanitization()
        {
            Assert.Equal(CloakDiskNames.NoCollectionFolder, CloakDiskNames.CollectionFolder(null));
            Assert.Equal(CloakDiskNames.NoCollectionFolder, CloakDiskNames.CollectionFolder("   "));
            Assert.Equal("Knight", CloakDiskNames.MaskCollectionNameForLookup("Player Prefab"));
            Assert.Equal("Knight", CloakDiskNames.MaskCollectionNameForLookup("player prefab"));
            Assert.Equal("Hornet Cln", CloakDiskNames.MaskCollectionNameForLookup("Hornet Cln"));

            Assert.Equal("atlas0", CloakDiskNames.MaterialSpritesheetStem("atlas0 (Instance)"));
            Assert.Equal("atlas2", CloakDiskNames.MaterialSpritesheetStem("atlas2"));
            Assert.Null(CloakDiskNames.MaterialSpritesheetStem("(Instance)"));
            Assert.Null(CloakDiskNames.MaterialSpritesheetStem("(Clone)"));
            Assert.Null(CloakDiskNames.MaterialSpritesheetStem("   "));

            Assert.Equal("tex", CloakDiskNames.SanitizeFileStem(".."));
            Assert.Equal("tex", CloakDiskNames.SanitizeFileStem(""));
        }

        [Fact]
        public void MaskCacheKey_IsolatesDifferentMaterialStemsOnSameTexture()
        {
            var k1 = new CloakMaskManager.MaskCacheKey(42, "Knight", "atlas0");
            var k2 = new CloakMaskManager.MaskCacheKey(42, "Knight", "ATLAS0");
            var k3 = new CloakMaskManager.MaskCacheKey(42, "Knight", "atlas1");
            var k4 = new CloakMaskManager.MaskCacheKey(42, "Knight", null);

            Assert.Equal(k1, k2);
            Assert.Equal(k1.GetHashCode(), k2.GetHashCode());
            Assert.NotEqual(k1, k3);
            Assert.NotEqual(k1, k4);
        }

        [Fact]
        public void CloakPaletteConfig_ParsesJsonAndAllowlistWildcards()
        {
            CloakPaletteConfig.ApplyDefaults();
            try
            {
                const string json = """
                {
                  "debugLogging": true,
                  "maskResolutionDebugLogging": true,
                  "mapIconDebugLogging": true,
                  "spritesheetOverlayText": true,
                  "heroMeshRescanIntervalFrames": 12,
                  "dumpDiscoveredTextures": true,
                  "missingMaskDumpAllowlist": ["exact_frame.png", "witch_*"],
                  "missingMaskDumpAllowlistSweepDelaysSec": [5, 30.5]
                }
                """;

                Assert.True(CloakPaletteConfig.TryApplyPaletteJson(json));
                Assert.True(CloakPaletteConfig.DebugLogging);
                Assert.True(CloakPaletteConfig.MaskResolutionDebugLogging);
                Assert.True(CloakPaletteConfig.MapIconDebugLogging);
                Assert.True(CloakPaletteConfig.SpritesheetOverlayText);
                Assert.Equal(12, CloakPaletteConfig.HeroMeshRescanIntervalFrames);
                Assert.True(CloakPaletteConfig.DumpDiscoveredTextures);
                Assert.Equal(new[] { 5f, 30.5f }, CloakPaletteConfig.MissingMaskDumpAllowlistSweepDelaysSec);

                Assert.True(CloakPaletteConfig.ShouldAutoDumpMissingMask("exact_frame"));
                Assert.True(CloakPaletteConfig.ShouldAutoDumpMissingMask("EXACT_FRAME.png"));
                Assert.True(CloakPaletteConfig.ShouldAutoDumpMissingMask("witch_down_slash0001"));
                Assert.False(CloakPaletteConfig.ShouldAutoDumpMissingMask("other_frame"));
            }
            finally
            {
                CloakPaletteConfig.ApplyDefaults();
            }
        }

        [Fact]
        public void HornetCloakColorInterop_ChainsModifiersInOrder()
        {
            Func<CloakColor, CloakColor> mod1 = c => new CloakColor((byte)(c.R + 10), c.G, c.B);
            Func<CloakColor, CloakColor> mod2 = c => new CloakColor(c.R, (byte)(c.G + 20), c.B);

            HornetCloakColorInterop.ModifyLocalCloakColorBeforeApply += mod1;
            HornetCloakColorInterop.ModifyLocalCloakColorBeforeApply += mod2;
            try
            {
                var result = HornetCloakColorInterop.ApplyCloakColorModifiers(new CloakColor(1, 2, 3));
                Assert.Equal(new CloakColor(11, 22, 3), result);
            }
            finally
            {
                HornetCloakColorInterop.ModifyLocalCloakColorBeforeApply -= mod1;
                HornetCloakColorInterop.ModifyLocalCloakColorBeforeApply -= mod2;
            }
        }

        [Fact]
        public void RemoteReapplyTracker_SupersedesStaleGenerations()
        {
            var tracker = new RemoteReapplyTracker();
            var older = new CloakNetAppearance(new CloakColor(255, 0, 0), 100);
            var newer = new CloakNetAppearance(new CloakColor(0, 255, 0), 150);

            var g1 = tracker.Register(targetId: 99, older);
            var g2 = tracker.Register(targetId: 99, newer);

            Assert.True(g2 > g1);
            Assert.False(tracker.TryGetCurrent(99, g1, out _));
            Assert.True(tracker.TryGetCurrent(99, g2, out var resolved));
            Assert.Equal(newer, resolved);

            // Completing the stale generation must NOT evict the active newer generation.
            tracker.Complete(99, g1);
            Assert.True(tracker.TryGetCurrent(99, g2, out resolved));
            Assert.Equal(newer, resolved);

            tracker.Complete(99, g2);
            Assert.False(tracker.TryGetCurrent(99, g2, out _));
        }

        [Fact]
        public void ModMenuHexDescription_MatchesColorInputValidation()
        {
            Assert.DoesNotContain("#", HexColorModMenuElement.ModMenuHexDescription);
            Assert.DoesNotContain("r,g,b", HexColorModMenuElement.ModMenuHexDescription);
        }
    }
}

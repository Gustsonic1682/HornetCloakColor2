using System.Collections;
using BepInEx;
using BepInEx.Logging;
using HornetCloakColor.Client;
using HornetCloakColor.Interop;
using HornetCloakColor.Shared;
using Silksong.ModMenu;
using UnityEngine;

namespace HornetCloakColor
{
    /// <summary>
    /// BepInEx entry point. Applies the local cloak color to Hornet and, if SSMP is
    /// installed, loads <c>HornetCloakColor.SSMP.Client.dll</c> for multiplayer sync.
    /// SSMP is a <b>soft</b> dependency — without it the mod works solo with zero errors.
    /// </summary>
    [BepInAutoPlugin(id: "hornet.cloak.color")]
    [BepInDependency(ModMenuPlugin.Id)]
    [BepInDependency(SsmpLoader.SsmpGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public partial class HornetCloakColorPlugin : BaseUnityPlugin, ICloakRuntimeHost
    {
        internal static HornetCloakColorPlugin? Instance { get; private set; }
        internal static ManualLogSource? LogSource { get; private set; }
        internal CloakColorConfig ColorConfig { get; private set; } = null!;
        internal UsernameColorConfig UsernameColorConfig { get; private set; } = null!;
        internal ISsmpIntegration? Ssmp { get; private set; }

        private void Awake()
        {
            Instance = this;
            LogSource = Logger;

            CloakPaletteConfig.Load();
            CloakSpritesheetOverlay.EnsureCreated();

            var sweepDelays = CloakPaletteConfig.MissingMaskDumpAllowlistSweepDelaysSec;
            if (sweepDelays != null && sweepDelays.Length > 0)
                StartCoroutine(AllowlistMissingMaskSweepRoutine(sweepDelays));

            // Stand up the scene-wide scanner before the hero loads so orphan Hornet
            // renderers (steam-vent recoil, item-get pose, etc.) get tinted as soon as
            // they appear, even if the hero's hierarchy never owns them.
            CloakSceneScanner.EnsureCreated();

            ColorConfig = new CloakColorConfig(Config);
            UsernameColorConfig = new UsernameColorConfig(Config);
            CloakColorApplier.SetLocalSceneColor(ColorConfig.EffectiveColor);

            MapMaskHarmonyPatcher.Apply();

            CloakSpawnHookHarmonyPatcher.Apply();
            CloakTk2dHarmonyPatcher.Apply();
            CloakMeshRendererEnableHarmonyPatcher.Apply();
            CloakHeroDamageHarmonyPatcher.Apply();

            // Soft-load SSMP integration only when SSMP is actually installed.
            // Because SSMP is a SoftDependency, BepInEx guarantees SSMP has loaded before Awake() if present.
            Ssmp = SsmpLoader.TryLoad(this);

            ColorConfig.ColorChanged += OnConfigColorChanged;
            UsernameColorConfig.UsernameTintChanged += OnUsernameTintConfigChanged;

            HeroController.OnHeroInstanceSet += OnHeroInstanceSet;

            Log.Info($"{Name} v{Version} loaded.");
        }

        private IEnumerator AllowlistMissingMaskSweepRoutine(float[] delaysSec)
        {
            foreach (var sec in delaysSec)
            {
                if (sec > 0f)
                    yield return new WaitForSecondsRealtime(sec);

                CloakMaskManager.SweepAllowlistedLoadedTexturesForMissingMaskDumps();
            }
        }

        private void OnHeroInstanceSet(HeroController hero)
        {
            var color = ColorConfig.EffectiveColor;
            CloakColorApplier.Apply(hero.gameObject, color);
            CloakColorApplier.SetLocalSceneColor(color);

            PushLocalCloakToSsmp();
            PushLocalUsernameToSsmpAndVisual();
        }

        private void OnConfigColorChanged(CloakColor color)
        {
            if (CloakPaletteConfig.DebugLogging)
                Log.Info($"Cloak color changed to {color}");

            if (HeroController.SilentInstance != null)
                CloakColorApplier.Apply(HeroController.SilentInstance.gameObject, color);

            CloakColorApplier.SetLocalSceneColor(color);
            PushLocalCloakToSsmp();

            LocalMapMaskTint.Refresh(global::GameManager.instance?.gameMap, color);
            MapMaskTint.BroadcastLocalColor(color);

            PushLocalUsernameToSsmpAndVisual();
        }

        private void OnUsernameTintConfigChanged()
        {
            PushLocalUsernameToSsmpAndVisual();
        }

        private void PushLocalCloakToSsmp() =>
            Ssmp?.OnLocalCloakChanged(GetLocalCloakAppearance());

        private void PushLocalUsernameToSsmpAndVisual()
        {
            if (Ssmp == null) return;

            if (UsernameColorConfig.IsDisabled)
                Ssmp.OnLocalUsernameChanged(false, CloakColor.Default);
            else
                Ssmp.OnLocalUsernameChanged(true, UsernameColorConfig.ResolveRgb(ColorConfig));

            Ssmp.RefreshLocalUsernameVisual();
        }

        // --- ICloakRuntimeHost implementation ---

        public CloakNetAppearance GetLocalCloakAppearance() =>
            new(
                ColorConfig.EffectiveColor,
                CloakNetAppearance.CentiFromMultiplier(ColorConfig.TextureSaturationBoost.Value));

        public bool IsLocalUsernameTintDisabled => UsernameColorConfig.IsDisabled;

        public CloakColor GetLocalUsernameRgb() => UsernameColorConfig.ResolveRgb(ColorConfig);

        public bool LogMapIconDiagnostics => CloakPaletteConfig.LogMapIconDiagnostics;

        public void ApplyRemoteCloak(GameObject playerObject, CloakNetAppearance appearance, bool scheduleReapply)
        {
            if (playerObject == null) return;

            CloakColorApplier.Apply(playerObject, appearance.Color, appearance.TextureSaturationMultiplier);
            if (scheduleReapply)
                MpRemoteCloakReapply.Schedule(playerObject, appearance);
        }

        public void AttachRemoteMapMaskTint(GameObject iconObject, ushort playerId, CloakColor color)
        {
            if (iconObject == null) return;
            var tint = iconObject.GetComponent<MapMaskTint>() ?? iconObject.AddComponent<MapMaskTint>();
            tint.InitRemote(playerId, color);
        }

        public void SetRemoteMapColor(ushort playerId, CloakColor color) =>
            PlayerMapMaskTintRegistry.SetColor(playerId, color);

        public void ClearRemoteMapColors() =>
            PlayerMapMaskTintRegistry.Clear();

        public Component? FindUsernameTmpUnder(GameObject root) =>
            UsernameTmpCompat.FindUnderHero(root);

        public Component? FindUsernameTmpOn(GameObject usernameObject) =>
            UsernameTmpCompat.FindOnGameObject(usernameObject);

        public void SetUsernameTmpColor(Component tmp, Color color) =>
            UsernameTmpCompat.SetColor(tmp, color);

        public Color? InvokeLocalUsernameInterop(in UsernameTintContext ctx) =>
            HornetCloakColorInterop.InvokeLocalUsernameInterop(ctx);

        public Color? InvokeRemoteUsernameInterop(in UsernameTintContext ctx) =>
            HornetCloakColorInterop.InvokeRemoteUsernameInterop(ctx);

        public void LogInfo(string message) => Log.Info(message);

        public void LogWarn(string message) => Log.Warn(message);
    }
}

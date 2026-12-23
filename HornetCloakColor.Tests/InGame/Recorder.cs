using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

[BepInPlugin("hornet.cloak.recorder", "Cloak Recorder", "1.0.0")]
public sealed class Recorder : BaseUnityPlugin
{
    const int Limit = 60;
    readonly List<Renderer> targets = new List<Renderer>();
    readonly System.Text.StringBuilder flashes = new System.Text.StringBuilder();
    readonly HashSet<int> lit = new HashSet<int>();
    readonly List<long> intervals = new List<long>(32768);
    readonly List<string> markers = new List<string>();
    MaterialPropertyBlock block;
    string folder, command, previousClip;
    bool armed, detailed;
    int previousFrame;
    int previousState, remaining, collections, lastGc;
    Scene lastScene;
    float nextPoll, nextScan;
    long start, last;

    static readonly List<(int Frame, long Ticks, int Count)> forced = new(128);
    static bool recordingMemory;
    Harmony memoryHooks;
    int firstFrame;

    static void BeforeCollect(out (long Ticks, int Count) __state) =>
        __state = (Stopwatch.GetTimestamp(), GC.CollectionCount(0));

    static void AfterCollect((long Ticks, int Count) __state)
    {
        if (recordingMemory)
            forced.Add((Time.frameCount, Stopwatch.GetTimestamp() - __state.Ticks,
                GC.CollectionCount(0) - __state.Count));
    }

    void StartMemory()
    {
        if (memoryHooks == null)
        {
            var hooks = new Harmony("hornet.cloak.recorder.memory");
            hooks.Patch(AccessTools.Method(typeof(GCManager), "ForceCollect"),
                new HarmonyMethod(typeof(Recorder), nameof(BeforeCollect)),
                new HarmonyMethod(typeof(Recorder), nameof(AfterCollect)));
            memoryHooks = hooks;
        }
        forced.Clear();
        firstFrame = Time.frameCount;
        recordingMemory = true;
    }

    void OnDestroy()
    {
        recordingMemory = false;
        memoryHooks?.UnpatchSelf();
    }

    IEnumerator Start()
    {
        folder = Path.Combine(Paths.GameRootPath, "CloakDiagnostics");
        Directory.CreateDirectory(folder);
        command = Path.Combine(folder, "command.txt");
        folder = Path.Combine(folder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
        Directory.CreateDirectory(folder);
        Logger.LogInfo("Recording directory " + folder);
        block = new MaterialPropertyBlock();
        var end = new WaitForEndOfFrame();
        while (true)
        {
            yield return end;
            try { Sample(); }
            catch (Exception e)
            {
                armed = false;
                recordingMemory = false;
                start = 0;
                Logger.LogError(e);
            }
        }
    }

    // Blocking GPU diagnostics are deliberately separate from the timing path.
    void CaptureMasks()
    {
        if (!SystemInfo.supportsAsyncGPUReadback)
            throw new NotSupportedException("GPU readback unavailable on this graphics device.");
        string file = Path.Combine(folder, Time.frameCount + "-masks.txt");
        using var writer = new StreamWriter(file);
        using var hash = System.Security.Cryptography.SHA256.Create();
        foreach (var texture in Resources.FindObjectsOfTypeAll<Texture2D>())
        {
            if (texture.format != TextureFormat.R8 ||
                !texture.name.StartsWith("CloakMask:", StringComparison.Ordinal)) continue;
            var request = UnityEngine.Rendering.AsyncGPUReadback.Request(texture, 0);
            request.WaitForCompletion();
            if (request.hasError) throw new IOException("GPU readback failed for " + texture.name);
            var bytes = request.GetData<byte>().ToArray();
            string digest = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
            writer.WriteLine($"{digest} {texture.width} {texture.height} {texture.name}");
        }
    }

    void Sample()
    {
        if (start != 0)
        {
            long now = Stopwatch.GetTimestamp();
            intervals.Add(now - last);
            last = now;
            // Keep the common path allocation-free. Only resolve names on transitions.
            var scene = SceneManager.GetActiveScene();
            int gc = GC.CollectionCount(0);
            if (scene != lastScene || gc != lastGc)
            {
                markers.Add($"{intervals.Count} {scene.name} {gc - collections}");
                lastScene = scene;
                lastGc = gc;
            }
            if (now - start >= 20 * Stopwatch.Frequency) FinishTiming();
            return;
        }

        bool manual = false;
        float time = Time.realtimeSinceStartup;
        if (time >= nextPoll)
        {
            nextPoll = time + .25f;
            if (File.Exists(command))
            {
                string action = File.ReadAllText(command).Trim();
                File.Delete(command);
                Logger.LogInfo(action + " at frame " + Time.frameCount);
                switch (action)
                {
                    case "masks":
                        armed = false;
                        CaptureMasks();
                        return;
                    case "memory":
                    case "time":
                        armed = false;
                        intervals.Clear();
                        markers.Clear();
                        lastScene = SceneManager.GetActiveScene();
                        collections = lastGc = GC.CollectionCount(0);
                        markers.Add($"0 {lastScene.name} 0");
                        if (action == "memory") StartMemory();
                        start = last = Stopwatch.GetTimestamp();
                        return;
                    case "frames":
                    case "arm":
                        detailed = action == "frames";
                        previousFrame = -1;
                        armed = true;
                        remaining = Limit;
                        previousClip = null;
                        previousState = 0;
                        nextScan = 0;
                        lit.Clear();
                        break;
                    case "stop": armed = false; break;
                    case "snap": manual = true; break;
                    default: Logger.LogWarning("Expected arm, frames, stop, snap, masks, memory or time"); break;
                }
            }
        }
        if (!armed && !manual) return;
        var hero = HeroController.SilentInstance;
        if (!hero || hero.cState == null) return;
        var body = hero.GetComponent<MeshRenderer>();
        if (!body) return;
        var animator = hero.GetComponent<tk2dSpriteAnimator>();
        string clip = animator ? animator.CurrentClip?.name : null;
        var s = hero.cState;
        int state = (s.dashing ? 1 : 0) | (s.isSprinting ? 2 : 0) | (s.attacking ? 4 : 0)
            | (s.hazardDeath ? 8 : 0) | (s.hazardRespawning ? 16 : 0) | (s.altAttack ? 32 : 0);
        // Witch dash attacks clear the movement flags before the strike plays.
        bool attackClip = clip?.IndexOf("Attack", StringComparison.OrdinalIgnoreCase) >= 0;
        bool changed = state != previousState || (clip != previousClip && (state != 0 || attackClip));
        int frame = animator ? animator.CurrentFrame : -1;
        // Hit-only clips can follow a dash after all movement flags have cleared.
        if (armed && detailed && (clip != previousClip || frame != previousFrame))
            changed = true;
        previousFrame = frame;
        previousState = state;
        previousClip = clip;

        // Include enemies without depending on scene-specific prefab names.
        if (time >= nextScan)
        {
            nextScan = time + 1;
            targets.Clear();
            targets.Add(body);
            foreach (var flash in FindObjectsByType<SpriteFlash>(FindObjectsSortMode.None))
                if (flash.TryGetComponent<Renderer>(out var target) && target != body)
                    targets.Add(target);
        }
        flashes.Clear();
        bool edge = false;
        foreach (var target in targets)
        {
            if (!target) continue;
            int id = target.GetInstanceID();
            target.GetPropertyBlock(block);
            float amount = block.GetFloat("_FlashAmount");
            if (amount <= 0 || !target.isVisible)
            {
                edge |= lit.Remove(id);
                continue;
            }
            edge |= lit.Add(id);
            flashes.Append($" {Hierarchy(target.transform)}={amount:F3} {block.GetColor("_FlashColor")}");
        }
        if (!manual && !changed && !edge) return;
        var mat = body.sharedMaterial;
        var mask = mat && mat.HasProperty("_CloakMaskTex") ? mat.GetTexture("_CloakMaskTex") : null;
        string file = Path.Combine(folder, Time.frameCount.ToString("D8"));
        string info = $"scene={SceneManager.GetActiveScene().name} crest={PlayerData.instance.CurrentCrestID} config={hero.Config?.name} clip={clip} frame={frame} " +
            $"state={state} shader={mat?.shader?.name} mask={mask?.name} flashes={flashes}";
        if (manual) info += DescribeMap();
        var texture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        try
        {
            texture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0, false);
            File.WriteAllBytes(file + ".png", texture.EncodeToPNG());
            File.WriteAllText(file + ".txt", info);
        }
        finally { Destroy(texture); }
        if (armed && --remaining == 0)
        {
            armed = false;
            Logger.LogInfo("Capture limit reached");
        }
    }


    // Inspect the loaded game only on manual snapshots. Keep SSMP optional for control runs.
    static string DescribeMap()
    {
        static object Field(object owner, string name) =>
            owner == null ? null : AccessTools.Field(owner.GetType(), name)?.GetValue(owner);

        static string Describe(GameObject icon)
        {
            if (!icon) return "missing";
            var renderer = icon.GetComponentInChildren<Renderer>(true);
            var sprite = icon.GetComponentInChildren<tk2dSprite>(true);
            return $"active={icon.activeInHierarchy} visible={renderer?.isVisible} " +
                $"position={icon.transform.localPosition} color={sprite?.color}";
        }

        var result = new System.Text.StringBuilder();
        try
        {
            var map = GameManager.instance.gameMap;
            if (map)
                result.Append($"\ncompass equipped={GlobalSettings.Gameplay.CompassTool.IsEquipped} {Describe(Field(map, "compassIcon") as GameObject)}");
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("ssmp", out var plugin))
                return result.Append("\nSSMP absent").ToString();
            var client = Field(Field(plugin.Instance, "_gameManager"), "_clientManager");
            if (Field(Field(client, "_mapManager"), "_mapEntries") is not IDictionary entries)
                return result.Append("\nSSMP map unavailable").ToString();
            result.Append($"\nSSMP entries={entries.Count}");
            foreach (DictionaryEntry item in entries)
            {
                var entry = item.Value;
                var type = entry.GetType();
                var icon = type.GetProperty("GameObject")?.GetValue(entry) as GameObject;
                var enabled = type.GetProperty("HasMapIcon")?.GetValue(entry);
                result.Append($"\nid={item.Key} hasIcon={enabled} {Describe(icon)}");
            }
        }
        catch (Exception ex) { result.Append($"\nMap inspection failed: {ex.Message}"); }
        return result.ToString();
    }

    static string Hierarchy(Transform t) => t.parent ? Hierarchy(t.parent) + "/" + t.name : t.name;

    void FinishTiming()
    {
        start = 0;
        int gc = GC.CollectionCount(0) - collections;
        string file = Path.Combine(folder, Time.frameCount + "-timing.txt");
        using (var output = File.CreateText(file))
        {
            output.WriteLine($"frequency={Stopwatch.Frequency} gc0={gc} scene={SceneManager.GetActiveScene().name}");
            foreach (long interval in intervals) output.WriteLine(interval);
        }
        File.WriteAllLines(Path.ChangeExtension(file, "events"), markers);
        if (recordingMemory)
        {
            recordingMemory = false;
            using var output = File.CreateText(Path.ChangeExtension(file, "memory"));
            output.WriteLine($"firstFrame={firstFrame} frequency={Stopwatch.Frequency}");
            foreach (var sample in forced)
                output.WriteLine($"gc {sample.Frame - firstFrame} {sample.Ticks} {sample.Count}");
        }
        intervals.Sort();
        double Millis(long ticks) => 1000d * ticks / Stopwatch.Frequency;
        double Percentile(double p) => Millis(intervals[(int)Math.Ceiling(p * intervals.Count) - 1]);
        Logger.LogInfo($"Frames={intervals.Count} median={Percentile(.5):F2} p95={Percentile(.95):F2} " +
            $"p99={Percentile(.99):F2} max={Percentile(1):F2} ms over50={intervals.FindAll(t => Millis(t) > 50).Count} gc0={gc}");
    }
}

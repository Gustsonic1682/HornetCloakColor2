using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HornetCloakColor.Protocol;
using HornetCloakColor.Shared;
using UnityEngine;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// Startup-indexed, R8 GPU-only cloak mask loader and cache.
    /// <list type="bullet">
    ///   <item>Scans <c>CloakMasks/</c> once at plugin startup via <see cref="MaskIndex"/> — zero <c>File.Exists</c> I/O in hot hooks.</item>
    ///   <item>Decodes mask PNGs into 1-byte-per-pixel <see cref="TextureFormat.R8"/> with <c>makeNoLongerReadable: true</c> (~8x memory reduction).</item>
    ///   <item>Tracks a scene-change generation stamp so <see cref="EvictTransientMasks"/> only evicts non-resident masks
    ///         not used in the newly active scene, and assigns stable pool keys per canonical path so reloaded masks reuse material clones.</item>
    /// </list>
    /// </summary>
    internal static class CloakMaskManager
    {
        internal readonly struct MaskCacheKey : IEquatable<MaskCacheKey>
        {
            public readonly int TextureInstanceId;
            public readonly string CollectionStem;
            public readonly string? MaterialStem;

            public MaskCacheKey(int textureInstanceId, string collectionStem, string? materialStem)
            {
                TextureInstanceId = textureInstanceId;
                CollectionStem = collectionStem;
                MaterialStem = materialStem;
            }

            public bool Equals(MaskCacheKey other) =>
                TextureInstanceId == other.TextureInstanceId
                && string.Equals(CollectionStem, other.CollectionStem, StringComparison.Ordinal)
                && string.Equals(MaterialStem, other.MaterialStem, StringComparison.OrdinalIgnoreCase);

            public override bool Equals(object? obj) => obj is MaskCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    var h = TextureInstanceId;
                    h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(CollectionStem);
                    h = (h * 397) ^ (MaterialStem != null ? StringComparer.OrdinalIgnoreCase.GetHashCode(MaterialStem) : 0);
                    return h;
                }
            }

            public override string ToString() =>
                MaterialStem != null
                    ? $"{TextureInstanceId}:{CollectionStem}:{MaterialStem}"
                    : $"{TextureInstanceId}:{CollectionStem}";
        }

        private static readonly Dictionary<string, Texture2D> ByMaskFilePath = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<MaskCacheKey, Texture2D?> ByTextureCollectionKey = new();
        private static readonly Dictionary<string, Texture2D?> ByTexture2DMaskName = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> LastUsedSceneGenByPath = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> StablePoolKeyByPath = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, int> StablePoolKeyByTextureId = new();
        private static readonly HashSet<MaskCacheKey> MaskDiagLoggedCompositeKeys = new();
        private static readonly HashSet<string> DumpedOriginalPaths = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> DumpedTemplatePaths = new(StringComparer.OrdinalIgnoreCase);

        private static string? _pluginDir;
        private static MaskIndex? _maskIndex;
        private static Texture2D? _blackWeight1x1;
        private static int _sceneGeneration = 1;
        private static int _nextStablePoolKey = 1;

        private static string PluginDir
        {
            get
            {
                if (_pluginDir != null) return _pluginDir;
                var dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                _pluginDir = string.IsNullOrEmpty(dir) ? string.Empty : dir;
                return _pluginDir;
            }
        }

        private static MaskIndex Index
        {
            get
            {
                if (_maskIndex != null) return _maskIndex;
                var dir = string.IsNullOrEmpty(PluginDir) ? string.Empty : Path.Combine(PluginDir, "CloakMasks");
                _maskIndex = MaskIndex.BuildFromDirectory(dir);
                if (CloakDebugConfig.DebugLogging)
                {
                    Log.Info($"[CloakMasks] Indexed {_maskIndex.Tk2dMaskCount} tk2d mask(s) and {_maskIndex.Texture2DMaskCount} Texture2D mask(s).");
                }
                return _maskIndex;
            }
        }

        /// <summary>Eagerly builds the startup <see cref="MaskIndex"/> during plugin <c>Awake</c>.</summary>
        internal static void InitializeIndex() => _ = Index;

        /// <summary>Advances the scene generation so newly loaded masks are never evicted by the previous room's unload.</summary>
        internal static void OnActiveSceneChanged() => _sceneGeneration++;

        /// <summary>
        /// Stable per-file-path pool key for <see cref="CloakMaterialPool{TMat}"/> so a transient mask
        /// reloaded after eviction reuses the existing material clone instead of allocating a new one.
        /// </summary>
        internal static int GetStableMaskPoolKey(Texture2D? mask)
        {
            if (mask == null) return 0;
            return StablePoolKeyByTextureId.TryGetValue(mask.GetInstanceID(), out var stableKey)
                ? stableKey
                : mask.GetInstanceID();
        }

        private static void RegisterStablePoolKey(string path, Texture2D tex)
        {
            if (!StablePoolKeyByPath.TryGetValue(path, out var key))
            {
                key = _nextStablePoolKey++;
                StablePoolKeyByPath[path] = key;
            }
            StablePoolKeyByTextureId[tex.GetInstanceID()] = key;
        }

        /// <summary>R=0 fallback mask so the tint shader leaves pixels unchanged when no real mask exists.</summary>
        public static Texture2D BlackWeightMask
        {
            get
            {
                if (_blackWeight1x1 != null) return _blackWeight1x1;
                var fmt = SystemInfo.SupportsTextureFormat(TextureFormat.R8) ? TextureFormat.R8 : TextureFormat.RGBA32;
                var t = new Texture2D(1, 1, fmt, mipChain: false, linear: true);
                if (fmt == TextureFormat.R8)
                    t.LoadRawTextureData(new byte[] { 0 });
                else
                    t.SetPixel(0, 0, Color.clear);
                t.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                t.name = "CloakMask:BlackFallback";
                return _blackWeight1x1 = t;
            }
        }

        internal static bool IsMaskConfirmedAbsentForBinding(
            Texture mainTex,
            string? tk2dCollectionName,
            string? materialName = null)
        {
            if (mainTex == null || mainTex.width <= 0)
                return false;

            var collectionStem = CloakDiskNames.CollectionFolder(tk2dCollectionName);
            var materialStem = CloakDiskNames.MaterialSpritesheetStem(materialName);
            var key = new MaskCacheKey(mainTex.GetInstanceID(), collectionStem, materialStem);
            return ByTextureCollectionKey.TryGetValue(key, out var v) && v == null;
        }

        internal static bool MatchesTexture2DFamily(string? value) =>
            Index.MatchesTexture2DFamily(value);

        /// <summary>
        /// Evicts non-resident (room/boss/cutscene) tk2d masks and standalone Texture2D masks that were NOT
        /// referenced in the current scene generation, keeping VRAM bounded without thrashing newly loaded rooms.
        /// </summary>
        internal static void EvictTransientMasks()
        {
            var evictedTextures = new HashSet<Texture2D>();
            List<string>? tk2dPathsToRemove = null;

            foreach (var kvp in ByMaskFilePath)
            {
                var folder = Path.GetFileName(Path.GetDirectoryName(kvp.Key));
                if (MaskIndex.IsResidentCollection(folder))
                    continue;
                if (LastUsedSceneGenByPath.TryGetValue(kvp.Key, out var usedGen) && usedGen >= _sceneGeneration)
                    continue;

                (tk2dPathsToRemove ??= new List<string>()).Add(kvp.Key);
                if (kvp.Value != null && kvp.Value != _blackWeight1x1)
                    evictedTextures.Add(kvp.Value);
            }

            if (tk2dPathsToRemove != null)
            {
                for (var i = 0; i < tk2dPathsToRemove.Count; i++)
                {
                    ByMaskFilePath.Remove(tk2dPathsToRemove[i]);
                    LastUsedSceneGenByPath.Remove(tk2dPathsToRemove[i]);
                }
            }

            List<string>? t2dPathsToRemove = null;
            foreach (var kvp in ByTexture2DMaskName)
            {
                if (LastUsedSceneGenByPath.TryGetValue(kvp.Key, out var usedGen) && usedGen >= _sceneGeneration)
                    continue;

                (t2dPathsToRemove ??= new List<string>()).Add(kvp.Key);
                if (kvp.Value != null && kvp.Value != _blackWeight1x1)
                    evictedTextures.Add(kvp.Value);
            }

            if (t2dPathsToRemove != null)
            {
                for (var i = 0; i < t2dPathsToRemove.Count; i++)
                {
                    ByTexture2DMaskName.Remove(t2dPathsToRemove[i]);
                    LastUsedSceneGenByPath.Remove(t2dPathsToRemove[i]);
                }
            }

            List<MaskCacheKey>? keysToRemove = null;
            foreach (var kvp in ByTextureCollectionKey)
            {
                var shouldRemove = kvp.Value != null
                    ? evictedTextures.Contains(kvp.Value)
                    : !MaskIndex.IsResidentCollection(kvp.Key.CollectionStem);
                if (shouldRemove)
                    (keysToRemove ??= new List<MaskCacheKey>()).Add(kvp.Key);
            }

            if (keysToRemove != null)
            {
                for (var i = 0; i < keysToRemove.Count; i++)
                    ByTextureCollectionKey.Remove(keysToRemove[i]);
            }

            foreach (var tex in evictedTextures)
            {
                StablePoolKeyByTextureId.Remove(tex.GetInstanceID());
                UnityEngine.Object.Destroy(tex);
            }

            if (evictedTextures.Count > 0)
            {
                CloakMaterialApplier.InvalidateAll();
                CloakSpriteRendererTint.InvalidateAll();

                if (CloakDebugConfig.DebugLogging)
                    Log.Info($"[CloakMasks] Evicted {evictedTextures.Count} stale transient mask texture(s).");
            }
        }

        /// <summary>
        /// SpriteRenderer fallback masks under <c>CloakMasks/Texture2D/&lt;texture-or-sprite&gt;.png</c>.
        /// Validates texture dimensions on both cache hits and fresh loads.
        /// </summary>
        public static bool TryGetTexture2DMask(Texture? texture, string? spriteName, out Texture2D mask)
        {
            mask = BlackWeightMask;
            if (string.IsNullOrEmpty(PluginDir))
                return false;

            var textureName = texture != null ? texture.name : null;
            if (!Index.TryResolveTexture2DMaskPath(textureName, spriteName, out var path))
            {
                if (CloakDebugConfig.DumpDiscoveredTextures && texture != null && texture.width > 0 && texture.height > 0)
                {
                    if (!string.IsNullOrWhiteSpace(textureName) && CloakDebugConfig.ShouldAutoDumpMissingMask(textureName))
                    {
                        var dumpPath = Path.Combine(PluginDir, "CloakMasks", "Texture2D", $"{CloakDiskNames.SanitizeFileStem(textureName)}.png");
                        MaybeDumpDiscoveredTextureFiles(texture, dumpPath, createEmptyMask: true, missingMaskAutoDump: true);
                    }
                    else if (!string.IsNullOrWhiteSpace(spriteName)
                             && !string.Equals(spriteName, textureName, StringComparison.Ordinal)
                             && CloakDebugConfig.ShouldAutoDumpMissingMask(spriteName))
                    {
                        var dumpPath = Path.Combine(PluginDir, "CloakMasks", "Texture2D", $"{CloakDiskNames.SanitizeFileStem(spriteName)}.png");
                        MaybeDumpDiscoveredTextureFiles(texture, dumpPath, createEmptyMask: true, missingMaskAutoDump: true);
                    }
                }

                return false;
            }

            if (ByTexture2DMaskName.TryGetValue(path, out var cached))
            {
                if (cached == null) return false;
                if (texture != null && (cached.width != texture.width || cached.height != texture.height))
                    return false;

                LastUsedSceneGenByPath[path] = _sceneGeneration;
                mask = cached;
                return true;
            }

            var maskTex = LoadMaskFromDisk(path);
            if (maskTex == null)
            {
                ByTexture2DMaskName[path] = null;
                return false;
            }

            var stem = Path.GetFileNameWithoutExtension(path);
            maskTex.wrapMode = TextureWrapMode.Clamp;
            maskTex.filterMode = FilterMode.Bilinear;
            maskTex.name = $"CloakMask:Texture2D/{stem}";
            RegisterStablePoolKey(path, maskTex);
            ByTexture2DMaskName[path] = maskTex;
            LastUsedSceneGenByPath[path] = _sceneGeneration;

            if (texture != null && (maskTex.width != texture.width || maskTex.height != texture.height))
            {
                Log.Warn($"[CloakMasks] '{path}' size {maskTex.width}x{maskTex.height} does not match texture " +
                         $"'{texture.name}' ({texture.width}x{texture.height}). Ignoring for this binding.");
                return false;
            }

            if (texture != null && CloakDebugConfig.DumpDiscoveredTextures
                && CloakDebugConfig.ShouldAutoDumpMissingMask(textureName ?? spriteName))
            {
                MaybeDumpDiscoveredTextureFiles(texture, path, createEmptyMask: false);
            }

            mask = maskTex;
            return true;
        }

        /// <summary>
        /// Returns an R8 linear <see cref="Texture2D"/> mask for <paramref name="mainTex"/> if one is indexed
        /// and matches the atlas dimensions. Missing or invalid masks return <c>false</c> with zero filesystem probes.
        /// </summary>
        public static bool TryGetMaskForMainTexture(
            Texture? mainTex,
            string? tk2dCollectionName,
            out Texture2D mask,
            string? materialName = null)
        {
            mask = BlackWeightMask;

            if (mainTex == null || string.IsNullOrEmpty(PluginDir))
                return false;
            if (mainTex.width <= 0 || mainTex.height <= 0)
                return false;

            var stemPrimary = CloakDiskNames.CollectionFolder(tk2dCollectionName);
            var texId = mainTex.GetInstanceID();
            var materialStemRaw = CloakDiskNames.MaterialSpritesheetStem(materialName);
            var compositeKey = new MaskCacheKey(texId, stemPrimary, materialStemRaw);

            var logDetail = CloakDebugConfig.LogMaskResolutionDiagnostics
                            && !MaskDiagLoggedCompositeKeys.Contains(compositeKey);

            void FinishMaskDiag()
            {
                if (logDetail)
                    MaskDiagLoggedCompositeKeys.Add(compositeKey);
            }

            if (ByTextureCollectionKey.TryGetValue(compositeKey, out var cachedById))
            {
                if (cachedById == null)
                {
                    if (logDetail)
                    {
                        Log.Info($"[CloakMasksDiag] cache hit — no mask for compositeKey={compositeKey} tex='{mainTex.name}' id={texId}");
                        FinishMaskDiag();
                    }

                    return false;
                }

                if (cachedById.width != mainTex.width || cachedById.height != mainTex.height)
                    return false;

                mask = cachedById;
                return true;
            }

            var texName = string.IsNullOrEmpty(mainTex.name) ? $"tex_{texId}" : mainTex.name;
            if (!Index.TryResolveTk2dMaskPath(tk2dCollectionName, texName, materialName, out var resolvedPath))
            {
                if (CloakDebugConfig.DumpDiscoveredTextures && CloakDebugConfig.ShouldAutoDumpMissingMask(mainTex.name))
                {
                    var dumpPath = Path.Combine(PluginDir, "CloakMasks", stemPrimary, $"{CloakDiskNames.SanitizeFileStem(texName)}.png");
                    MaybeDumpDiscoveredTextureFiles(mainTex, dumpPath, createEmptyMask: true, missingMaskAutoDump: true);
                }

                ByTextureCollectionKey[compositeKey] = null;
                if (logDetail)
                {
                    Log.Info($"[CloakMasksDiag] RESULT: no indexed mask for compositeKey={compositeKey} tex='{mainTex.name}'");
                    FinishMaskDiag();
                }

                return false;
            }

            if (ByMaskFilePath.TryGetValue(resolvedPath, out var alreadyLoaded) && alreadyLoaded != null)
            {
                LastUsedSceneGenByPath[resolvedPath] = _sceneGeneration;
                if (alreadyLoaded.width != mainTex.width || alreadyLoaded.height != mainTex.height)
                {
                    Log.Warn($"[CloakMasks] '{resolvedPath}' size {alreadyLoaded.width}x{alreadyLoaded.height} does not match atlas " +
                             $"'{mainTex.name}' ({mainTex.width}x{mainTex.height}). Ignoring for this binding.");
                    ByTextureCollectionKey[compositeKey] = null;
                    return false;
                }

                ByTextureCollectionKey[compositeKey] = alreadyLoaded;
                mask = alreadyLoaded;
                return true;
            }

            var maskTex = LoadMaskFromDisk(resolvedPath);
            if (maskTex == null)
            {
                ByTextureCollectionKey[compositeKey] = null;
                if (logDetail)
                {
                    Log.Info($"[CloakMasksDiag] RESULT: failed load for '{resolvedPath}'");
                    FinishMaskDiag();
                }

                return false;
            }

            maskTex.wrapMode = TextureWrapMode.Clamp;
            maskTex.filterMode = FilterMode.Bilinear;
            var folderStem = Path.GetFileName(Path.GetDirectoryName(resolvedPath)) ?? stemPrimary;
            var loadedStem = Path.GetFileNameWithoutExtension(resolvedPath) ?? texName;
            maskTex.name = $"CloakMask:{folderStem}/{loadedStem}";

            RegisterStablePoolKey(resolvedPath, maskTex);
            ByMaskFilePath[resolvedPath] = maskTex;
            LastUsedSceneGenByPath[resolvedPath] = _sceneGeneration;

            if (maskTex.width != mainTex.width || maskTex.height != mainTex.height)
            {
                Log.Warn($"[CloakMasks] '{resolvedPath}' size {maskTex.width}x{maskTex.height} does not match atlas " +
                         $"'{mainTex.name}' ({mainTex.width}x{mainTex.height}). Ignoring for this binding.");
                ByTextureCollectionKey[compositeKey] = null;
                if (logDetail) FinishMaskDiag();
                return false;
            }

            ByTextureCollectionKey[compositeKey] = maskTex;

            if (CloakDebugConfig.DumpDiscoveredTextures)
                MaybeDumpDiscoveredTextureFiles(mainTex, resolvedPath, createEmptyMask: false);

            mask = maskTex;
            if (logDetail)
            {
                Log.Info($"[CloakMasksDiag] RESULT: OK loaded R8 mask '{maskTex.name}' ({maskTex.width}x{maskTex.height}, fmt={maskTex.format})");
                FinishMaskDiag();
            }

            return true;
        }

        public static void SweepAllowlistedLoadedTexturesForMissingMaskDumps()
        {
            var hasAllowEntries = (CloakDebugConfig.MissingMaskDumpAllowlist?.Count ?? 0) > 0
                                  || (CloakDebugConfig.MissingMaskDumpAllowlistPrefixes?.Count ?? 0) > 0;
            if (!hasAllowEntries || string.IsNullOrEmpty(PluginDir) || !CloakDebugConfig.DumpDiscoveredTextures)
                return;

            var texes = Resources.FindObjectsOfTypeAll<Texture2D>();
            var dumped = 0;
            var matched = 0;
            var skipped = 0;
            foreach (var tex in texes)
            {
                if (tex == null || tex.width <= 0 || tex.height <= 0)
                    continue;

                var stem = CloakDiskNames.SanitizeFileStem(tex.name);
                if (stem.Length == 0 || !CloakDebugConfig.ShouldAutoDumpMissingMask(tex.name))
                    continue;

                matched++;
                var path = Path.Combine(PluginDir, "CloakMasks", "Texture2D", $"{stem}.png");
                if (File.Exists(path))
                {
                    skipped++;
                    continue;
                }

                MaybeDumpDiscoveredTextureFiles(tex, path, createEmptyMask: true, missingMaskAutoDump: true);
                dumped++;
            }

            Log.Info(
                $"[CloakMasks] allowlistSweep: scanned {texes.Length} Texture2D(s); matched={matched}; skipped={skipped}; wrote={dumped}.");
        }

        private static Texture2D? LoadMaskFromDisk(string path)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: true);
                if (!decoded.LoadImage(bytes, markNonReadable: false))
                {
                    UnityEngine.Object.Destroy(decoded);
                    return null;
                }

                if (decoded.format == TextureFormat.R8 || !SystemInfo.SupportsTextureFormat(TextureFormat.R8))
                {
                    decoded.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                    return decoded;
                }

                var w = decoded.width;
                var h = decoded.height;
                var pixels = decoded.GetPixels32();
                UnityEngine.Object.Destroy(decoded);

                var r8 = new byte[w * h];
                for (var i = 0; i < r8.Length; i++)
                    r8[i] = pixels[i].r;

                var mask = new Texture2D(w, h, TextureFormat.R8, mipChain: false, linear: true);
                mask.LoadRawTextureData(r8);
                mask.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                return mask;
            }
            catch (Exception ex)
            {
                Log.Warn($"[CloakMasks] Failed to read '{path}': {ex.Message}");
                return null;
            }
        }

        private static void MaybeDumpDiscoveredTextureFiles(
            Texture mainTex,
            string maskPath,
            bool createEmptyMask,
            bool missingMaskAutoDump = false)
        {
            if (!CloakDebugConfig.DumpDiscoveredTextures)
                return;

            var logTag = missingMaskAutoDump ? "missingMaskDump" : "dumpDiscoveredTextures";
            var dir = Path.GetDirectoryName(maskPath);
            var maskStem = Path.GetFileNameWithoutExtension(maskPath);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(maskStem))
                return;

            var w = mainTex.width;
            var h = mainTex.height;
            if (w <= 0 || h <= 0)
                return;

            Directory.CreateDirectory(dir);
            MaybeWriteOriginalTexture(mainTex, Path.Combine(dir, $"{maskStem}-original.png"), w, h, logTag);
            if (createEmptyMask)
                MaybeWriteEmptyMask(maskPath, w, h, logTag);
        }

        private static void MaybeWriteOriginalTexture(Texture mainTex, string outPath, int w, int h, string logTag)
        {
            if (DumpedOriginalPaths.Contains(outPath) || File.Exists(outPath))
                return;

            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(mainTex, rt);
                RenderTexture.active = rt;
                var dst = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
                dst.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                dst.Apply(false, false);
                File.WriteAllBytes(outPath, dst.EncodeToPNG());
                DumpedOriginalPaths.Add(outPath);
                Log.Info($"[CloakMasks] {logTag}: wrote '{outPath}'.");
                UnityEngine.Object.Destroy(dst);
            }
            catch (Exception ex)
            {
                Log.Warn($"[CloakMasks] {logTag}: could not write '{outPath}': {ex.Message}");
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static void MaybeWriteEmptyMask(string maskPath, int w, int h, string logTag)
        {
            if (DumpedTemplatePaths.Contains(maskPath) || File.Exists(maskPath))
                return;

            try
            {
                var mask = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
                var pixels = new Color32[w * h];
                mask.SetPixels32(pixels);
                mask.Apply(false, false);
                File.WriteAllBytes(maskPath, mask.EncodeToPNG());
                DumpedTemplatePaths.Add(maskPath);
                Log.Info($"[CloakMasks] {logTag}: wrote empty mask template '{maskPath}'.");
                UnityEngine.Object.Destroy(mask);
            }
            catch (Exception ex)
            {
                Log.Warn($"[CloakMasks] {logTag}: could not write empty mask '{maskPath}': {ex.Message}");
            }
        }
    }
}

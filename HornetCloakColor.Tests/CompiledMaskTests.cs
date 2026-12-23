using System;
using System.IO;
using HornetCloakColor.Client;
using StbImageSharp;
using Xunit;

namespace HornetCloakColor.Tests;

public class CompiledMaskTests
{
    [Fact]
    public void EveryShippedMaskMatchesTheSourceRedChannelInUnityRowOrder()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "CloakMasks");
        int checkedFiles = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.png", SearchOption.AllDirectories))
        {
            if (file.EndsWith("-original.png", StringComparison.OrdinalIgnoreCase)) continue;
            var png = File.ReadAllBytes(file);
            Assert.True(CompiledMask.TryRead(png, out var mask), file);
            var image = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
            Assert.Equal((image.Width, image.Height), (mask.Width, mask.Height));
            var bytes = new byte[mask.Width * mask.Height];
            mask.WriteIntoClearedBuffer(bytes);
            for (int row = 0; row < mask.Height; row++)
            {
                int src = row * mask.Width * 4;
                int dst = (mask.Height - 1 - row) * mask.Width;
                for (int x = 0; x < mask.Width; x++)
                    if (image.Data[src + x * 4] != bytes[dst + x])
                        Assert.Fail($"Red channel mismatch in {file} at ({x}, {row})");
            }
            checkedFiles++;
        }
        Assert.True(checkedFiles > 0);
    }

    [Fact]
    public void SharedAnimationFramesUseTheSameCompiledEntryOnlyForIdenticalSources()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "CloakMasks", "Texture2D");
        var sources = new System.Collections.Generic.Dictionary<long, byte[]>();
        int count = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.png"))
        {
            if (file.EndsWith("-original.png", StringComparison.OrdinalIgnoreCase)) continue;
            var png = File.ReadAllBytes(file);
            Assert.True(CompiledMask.TryRead(png, out var mask), file);
            if (!sources.TryAdd(mask.EntryOffset, png))
                Assert.True(sources[mask.EntryOffset].AsSpan().SequenceEqual(png), file);
            count++;
        }
        Assert.True(sources.Count < count);
    }

    [Fact]
    public void EditedMaskUsesPngFallback()
    {
        var png = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "CloakMasks", "Knight", "atlas1.png"));
        Assert.True(CompiledMask.TryRead(png, out var mask));
        Assert.Throws<ArgumentException>(() => mask.WriteIntoClearedBuffer(new byte[1]));
        png[^1] ^= 1;
        Assert.False(CompiledMask.TryRead(png, out _));
    }
}

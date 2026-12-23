using System.Security.Cryptography;
using StbImageSharp;

// Each entry is addressed by source content so user edits automatically bypass it.
var seen = new HashSet<string>();
using var output = new BinaryWriter(File.Create(args[1]));
foreach (var path in Directory.EnumerateFiles(args[0], "*.png", SearchOption.AllDirectories)
             .Where(p => !p.EndsWith("-original.png", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
{
    var png = File.ReadAllBytes(path);
    var hash = SHA256.HashData(png);
    if (!seen.Add(Convert.ToHexString(hash))) continue;
    var image = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
    var pixels = new byte[image.Width * image.Height];
    for (int y = 0; y < image.Height; ++y)
    for (int x = 0; x < image.Width; ++x)
        pixels[(image.Height - y - 1) * image.Width + x] = image.Data[4 * (y * image.Width + x)];

    // Emit only populated spans. Merge tiny gaps to keep the runtime copy count low.
    using var data = new MemoryStream();
    using var spans = new BinaryWriter(data);
    for (int i = 0; i < pixels.Length;)
    {
        if (pixels[i] == 0) { i++; continue; }
        int start = i, end = i + 1;
        while (++i < pixels.Length && i - end < 32)
            if (pixels[i] != 0) end = i + 1;
        spans.Write(start);
        spans.Write(end - start);
        spans.Write(pixels, start, end - start);
    }
    output.Write(hash);
    output.Write(image.Width);
    output.Write(image.Height);
    output.Write((int)data.Length);
    data.WriteTo(output.BaseStream);
}
Console.WriteLine($"Compiled {seen.Count} unique R8 masks ({output.BaseStream.Length:N0} bytes)");

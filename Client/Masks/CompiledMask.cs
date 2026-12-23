using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace HornetCloakColor.Client
{
    // Only build outputs supply dimensions and spans. A modified PNG misses the
    // content lookup and follows the regular Unity image loading path instead.
    internal readonly struct CompiledMask
    {
        // The compiler stores identical sources once, at the same offset for this build.
        public readonly long EntryOffset;
        public readonly int Width;
        public readonly int Height;
        private readonly byte[] _spans;

        private CompiledMask(long offset, int width, int height, byte[] spans)
        {
            EntryOffset = offset;
            Width = width;
            Height = height;
            _spans = spans;
        }

        public static bool TryRead(byte[] png, out CompiledMask mask)
        {
            mask = default;
            using var stream = typeof(CompiledMask).Assembly.GetManifestResourceStream("CloakMasks.bin");
            if (stream == null) return false;
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(png);
            using var reader = new BinaryReader(stream);
            var key = new byte[hash.Length];
            while (stream.Position < stream.Length)
            {
                if (reader.Read(key, 0, key.Length) != key.Length) throw new EndOfStreamException();
                int width = reader.ReadInt32(), height = reader.ReadInt32(), size = reader.ReadInt32();
                if (hash.AsSpan().SequenceEqual(key))
                {
                    mask = new CompiledMask(stream.Position, width, height, reader.ReadBytes(size));
                    return true;
                }
                stream.Position += size;
            }
            return false;
        }

        internal void WriteIntoClearedBuffer(Span<byte> destination)
        {
            if (destination.Length != checked(Width * Height))
                throw new ArgumentException("Expected a single R8 mip level.", nameof(destination));

            ReadOnlySpan<byte> data = _spans;
            while (!data.IsEmpty)
            {
                int start = BinaryPrimitives.ReadInt32LittleEndian(data);
                int length = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(4));
                data.Slice(8, length).CopyTo(destination.Slice(start, length));
                data = data.Slice(8 + length);
            }
        }
    }
}

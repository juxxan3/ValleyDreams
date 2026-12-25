using System;
using System.IO;
using System.IO.Compression;
using Microsoft.Xna.Framework;

namespace ValleyDreams.Watercolor
{
    /// <summary>v2.0.0: saves a picture as PNG without asking the graphics card, so it can be done outside the game's own thread.</summary>
    internal static class PngWriter
    {
        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        private static readonly uint[] CrcTable = BuildCrcTable();

        /// <summary>The picture without transparency, as a complete PNG file.</summary>
        public static byte[] Encode(Color[] pixels, int width, int height)
        {
            using var file = new MemoryStream();
            file.Write(Signature);

            var header = new byte[13];
            WriteInt(header, 0, width);
            WriteInt(header, 4, height);
            header[8] = 8;
            header[9] = 2;
            WriteChunk(file, "IHDR", header);

            using (var packed = new MemoryStream())
            {
                using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
                {
                    int stride = width * 3;
                    var row = new byte[stride + 1];
                    var previous = new byte[stride];
                    var current = new byte[stride];
                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0, o = 0; x < width; x++)
                        {
                            Color pixel = pixels[y * width + x];
                            current[o++] = pixel.R;
                            current[o++] = pixel.G;
                            current[o++] = pixel.B;
                        }

                        // Filter 4 (Paeth) is the one that packs paintings best
                        row[0] = 4;
                        for (int i = 0; i < stride; i++)
                        {
                            int left = i >= 3 ? current[i - 3] : 0;
                            int up = previous[i];
                            int corner = i >= 3 ? previous[i - 3] : 0;
                            row[i + 1] = (byte)(current[i] - Paeth(left, up, corner));
                        }

                        zlib.Write(row, 0, row.Length);
                        (previous, current) = (current, previous);
                    }
                }

                WriteChunk(file, "IDAT", packed.ToArray());
            }

            WriteChunk(file, "IEND", Array.Empty<byte>());
            return file.ToArray();
        }

        /// <summary>Writes the file at once: nobody ever finds half a picture.</summary>
        public static void Save(string path, Color[] pixels, int width, int height)
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
                Directory.CreateDirectory(folder);

            string temporary = path + ".tmp";
            File.WriteAllBytes(temporary, Encode(pixels, width, height));
            File.Move(temporary, path, overwrite: true);
        }

        private static int Paeth(int left, int up, int corner)
        {
            int guess = left + up - corner;
            int toLeft = Math.Abs(guess - left);
            int toUp = Math.Abs(guess - up);
            int toCorner = Math.Abs(guess - corner);
            return toLeft <= toUp && toLeft <= toCorner ? left : toUp <= toCorner ? up : corner;
        }

        private static void WriteChunk(Stream file, string name, byte[] data)
        {
            var length = new byte[4];
            WriteInt(length, 0, data.Length);
            file.Write(length);

            var body = new byte[4 + data.Length];
            for (int i = 0; i < 4; i++)
                body[i] = (byte)name[i];
            data.CopyTo(body, 4);
            file.Write(body);

            uint crc = 0xFFFFFFFF;
            foreach (byte value in body)
                crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);

            var check = new byte[4];
            WriteInt(check, 0, unchecked((int)(crc ^ 0xFFFFFFFF)));
            file.Write(check);
        }

        private static void WriteInt(byte[] target, int offset, int value)
        {
            target[offset] = (byte)(value >> 24);
            target[offset + 1] = (byte)(value >> 16);
            target[offset + 2] = (byte)(value >> 8);
            target[offset + 3] = (byte)value;
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                table[n] = c;
            }

            return table;
        }
    }
}

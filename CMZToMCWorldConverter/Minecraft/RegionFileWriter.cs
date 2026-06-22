/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System;

namespace CMZToMCWorldConverter.Minecraft
{
    /// <summary>
    /// Writes Minecraft Java Anvil .mca region files.
    /// </summary>
    internal static class RegionFileWriter
    {
        #region Constants

        private const int SectorBytes = 4096;
        private const int HeaderBytes = SectorBytes * 2;
        private const byte GZipCompression = 1;

        #endregion

        #region Public API

        public static void WriteAllRegions(string regionFolder, IEnumerable<MinecraftChunkBuilder> chunks)
        {
            WriteChunks(regionFolder, chunks);
        }

        /// <summary>
        /// Writes or updates the supplied chunks without needing every output chunk in memory at once.
        /// Existing region files are updated by appending new payload sectors and rewriting the header.
        /// </summary>
        public static void WriteChunks(string regionFolder, IEnumerable<MinecraftChunkBuilder> chunks)
        {
            Directory.CreateDirectory(regionFolder);

            var regions = new Dictionary<RegionKey, List<MinecraftChunkBuilder>>();
            foreach (MinecraftChunkBuilder chunk in chunks)
            {
                var key = new RegionKey(FloorDiv(chunk.ChunkX, 32), FloorDiv(chunk.ChunkZ, 32));
                if (!regions.TryGetValue(key, out List<MinecraftChunkBuilder> list))
                {
                    list = new List<MinecraftChunkBuilder>();
                    regions.Add(key, list);
                }

                list.Add(chunk);
            }

            foreach (KeyValuePair<RegionKey, List<MinecraftChunkBuilder>> kvp in regions)
                WriteOrUpdateRegion(regionFolder, kvp.Key, kvp.Value);
        }
        #endregion

        #region Region Writing

        private static void WriteOrUpdateRegion(string regionFolder, RegionKey regionKey, List<MinecraftChunkBuilder> chunks)
        {
            string path = Path.Combine(regionFolder, "r." + regionKey.RegionX + "." + regionKey.RegionZ + ".mca");

            int[] offsets = new int[1024];
            int[] counts = new int[1024];
            int[] timestamps = new int[1024];

            using (FileStream fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
            {
                EnsureRegionHeader(fs);
                ReadHeader(fs, offsets, counts, timestamps);

                int nowUnix = unchecked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());

                foreach (MinecraftChunkBuilder chunk in chunks)
                {
                    int localX = PositiveModulo(chunk.ChunkX, 32);
                    int localZ = PositiveModulo(chunk.ChunkZ, 32);
                    int index = GetIndex(localX, localZ);

                    byte[] chunkData = BuildRegionChunkPayload(chunk);
                    int sectors = (chunkData.Length + SectorBytes - 1) / SectorBytes;
                    if (sectors > 255)
                        throw new InvalidDataException("Chunk payload is too large for one Anvil location entry: " + chunk.ChunkX + "," + chunk.ChunkZ);

                    int sectorOffset = GetAppendSectorOffset(fs);
                    fs.Position = sectorOffset * (long)SectorBytes;
                    fs.Write(chunkData, 0, chunkData.Length);

                    int pad = (SectorBytes - (chunkData.Length % SectorBytes)) % SectorBytes;
                    if (pad > 0)
                        fs.Write(new byte[pad], 0, pad);

                    offsets[index] = sectorOffset;
                    counts[index] = sectors;
                    timestamps[index] = nowUnix;
                }

                WriteHeader(fs, offsets, counts, timestamps);
            }
        }

        private static void EnsureRegionHeader(FileStream fs)
        {
            if (fs.Length >= HeaderBytes)
                return;

            fs.SetLength(HeaderBytes);
        }

        private static int GetAppendSectorOffset(FileStream fs)
        {
            long length = fs.Length;
            long remainder = length % SectorBytes;
            if (remainder != 0)
            {
                length += SectorBytes - remainder;
                fs.SetLength(length);
            }

            long sector = length / SectorBytes;
            if (sector < 2)
                sector = 2;

            if (sector > 0xFFFFFF)
                throw new InvalidDataException("Region file exceeded the maximum sector offset supported by Anvil.");

            return checked((int)sector);
        }

        private static byte[] BuildRegionChunkPayload(MinecraftChunkBuilder chunk)
        {
            byte[] nbt = Nbt.WriteUncompressed(string.Empty, chunk.ToNbt());
            byte[] compressed;

            using (MemoryStream outMs = new MemoryStream())
            {
                using (GZipStream gzip = new GZipStream(outMs, CompressionMode.Compress, true))
                    gzip.Write(nbt, 0, nbt.Length);

                compressed = outMs.ToArray();
            }

            using (MemoryStream ms = new MemoryStream())
            using (BigEndianBinaryWriter writer = new BigEndianBinaryWriter(ms))
            {
                writer.WriteInt32(compressed.Length + 1);
                writer.WriteByte(GZipCompression);
                writer.WriteBytes(compressed);
                return ms.ToArray();
            }
        }

        private static void ReadHeader(Stream stream, int[] offsets, int[] counts, int[] timestamps)
        {
            stream.Position = 0;

            for (int i = 0; i < 1024; i++)
            {
                int b0 = stream.ReadByte();
                int b1 = stream.ReadByte();
                int b2 = stream.ReadByte();
                int b3 = stream.ReadByte();

                if (b0 < 0 || b1 < 0 || b2 < 0 || b3 < 0)
                    throw new EndOfStreamException("Unexpected end of Anvil region header.");

                offsets[i] = (b0 << 16) | (b1 << 8) | b2;
                counts[i] = b3;
            }

            for (int i = 0; i < 1024; i++)
            {
                int b0 = stream.ReadByte();
                int b1 = stream.ReadByte();
                int b2 = stream.ReadByte();
                int b3 = stream.ReadByte();

                if (b0 < 0 || b1 < 0 || b2 < 0 || b3 < 0)
                    throw new EndOfStreamException("Unexpected end of Anvil region timestamp table.");

                timestamps[i] = unchecked((int)((uint)(b0 << 24) | (uint)(b1 << 16) | (uint)(b2 << 8) | (uint)b3));
            }
        }

        private static void WriteHeader(Stream stream, int[] offsets, int[] counts, int[] timestamps)
        {
            stream.Position = 0;

            using (BigEndianBinaryWriter writer = new BigEndianBinaryWriter(stream))
            {
                for (int i = 0; i < 1024; i++)
                {
                    int offset = offsets[i];
                    int count = counts[i];

                    writer.WriteByte((byte)((offset >> 16) & 255));
                    writer.WriteByte((byte)((offset >> 8) & 255));
                    writer.WriteByte((byte)(offset & 255));
                    writer.WriteByte((byte)(count & 255));
                }

                for (int i = 0; i < 1024; i++)
                    writer.WriteInt32(timestamps[i]);
            }
        }
        #endregion

        #region Helpers

        private static int GetIndex(int localX, int localZ)
        {
            return localX + (localZ * 32);
        }

        private static int FloorDiv(int value, int divisor)
        {
            int result = value / divisor;
            int remainder = value % divisor;
            if (remainder != 0 && ((remainder < 0) != (divisor < 0)))
                result--;
            return result;
        }

        private static int PositiveModulo(int value, int divisor)
        {
            int result = value % divisor;
            return result < 0 ? result + divisor : result;
        }
        #endregion

        #region Helper Types

        private readonly struct RegionKey : IEquatable<RegionKey>
        {
            public readonly int RegionX;
            public readonly int RegionZ;

            public RegionKey(int regionX, int regionZ)
            {
                RegionX = regionX;
                RegionZ = regionZ;
            }

            public bool Equals(RegionKey other) { return RegionX == other.RegionX && RegionZ == other.RegionZ; }
            public override bool Equals(object obj) { return obj is RegionKey other && Equals(other); }
            public override int GetHashCode() { return (RegionX * 397) ^ RegionZ; }
        }
        #endregion
    }
}
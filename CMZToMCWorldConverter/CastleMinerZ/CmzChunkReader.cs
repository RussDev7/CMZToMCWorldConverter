/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.IO;
using System;

namespace CMZToMCWorldConverter.CastleMinerZ
{
    /// <summary>
    /// Reads CastleMiner Z native chunk delta files from a saved world folder.
    /// </summary>
    /// <remarks>
    /// CMZ chunk files are named from the chunk's world-space minimum corner:
    /// X{chunkX}Y-64Z{chunkZ}.dat.
    /// </remarks>
    public sealed class CmzWorldReader
    {
        #region Fields

        private static readonly Regex ChunkFileRegex = new Regex(@"^X(-?\d+)Y-64Z(-?\d+)\.dat$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly string _worldFolder;
        private readonly byte[] _saveDeviceKey;
        private readonly bool _allowRawChunkFiles;

        #endregion

        #region Properties

        public string WorldFolder { get { return _worldFolder; } }

        #endregion

        #region Construction

        public CmzWorldReader(string worldFolder, byte[] saveDeviceKey, bool allowRawChunkFiles)
        {
            if (string.IsNullOrWhiteSpace(worldFolder))
                throw new ArgumentException("CMZ world folder is required.", nameof(worldFolder));

            _worldFolder = Path.GetFullPath(worldFolder);
            _saveDeviceKey = saveDeviceKey;
            _allowRawChunkFiles = allowRawChunkFiles;

            if (!Directory.Exists(_worldFolder))
                throw new DirectoryNotFoundException("CMZ world folder was not found: " + _worldFolder);
        }
        #endregion

        #region Chunk Enumeration

        public IEnumerable<CmzChunkFile> GetChunkFiles()
        {
            foreach (string file in Directory.GetFiles(_worldFolder, "X*Y-64Z*.dat", SearchOption.TopDirectoryOnly))
            {
                Match match = ChunkFileRegex.Match(Path.GetFileName(file));
                if (!match.Success)
                    continue;

                int chunkX = int.Parse(match.Groups[1].Value);
                int chunkZ = int.Parse(match.Groups[2].Value);
                yield return new CmzChunkFile(file, chunkX, chunkZ);
            }
        }
        #endregion

        #region Chunk Reading

        public CmzChunkDelta ReadChunk(CmzChunkFile file)
        {
            byte[] raw = CmzSaveDevice.LoadPossiblyWrappedFile(file.Path, _saveDeviceKey, _allowRawChunkFiles);

            using (MemoryStream ms = new MemoryStream(raw, writable: false))
            using (BinaryReader reader = new BinaryReader(ms))
            {
                uint magic = reader.ReadUInt32();
                if (magic != CmzChunkDelta.ModernChunkMagic)
                    throw new InvalidDataException("Unexpected CMZ chunk magic in " + file.Path + ": " + magic);

                int count = reader.ReadInt32();
                if (count < 0)
                    throw new InvalidDataException("Negative CMZ chunk delta entry count in " + file.Path);

                var blocks = new List<CmzBlockRecord>(count);
                for (int i = 0; i < count; i++)
                {
                    int entry = reader.ReadInt32();
                    blocks.Add(CmzBlockRecord.FromDeltaEntry(file.ChunkX, file.ChunkZ, entry));
                }

                return new CmzChunkDelta(file.ChunkX, file.ChunkZ, blocks);
            }
        }
        #endregion
    }

    /// <summary>
    /// Identifies a CMZ chunk file and its world-space chunk origin.
    /// </summary>
    public sealed class CmzChunkFile
    {
        public readonly string Path;
        public readonly int ChunkX;
        public readonly int ChunkZ;

        public CmzChunkFile(string path, int chunkX, int chunkZ)
        {
            Path = path;
            ChunkX = chunkX;
            ChunkZ = chunkZ;
        }

        public override string ToString()
        {
            return ChunkX + "," + ChunkZ;
        }
    }

    /// <summary>
    /// A decoded CMZ chunk delta payload.
    /// </summary>
    public sealed class CmzChunkDelta
    {
        public const uint ModernChunkMagic = 3203334144U;

        public readonly int ChunkX;
        public readonly int ChunkZ;
        public readonly IReadOnlyList<CmzBlockRecord> Blocks;

        public CmzChunkDelta(int chunkX, int chunkZ, IReadOnlyList<CmzBlockRecord> blocks)
        {
            ChunkX = chunkX;
            ChunkZ = chunkZ;
            Blocks = blocks;
        }
    }

    /// <summary>
    /// One decoded block delta from a CMZ chunk file.
    /// </summary>
    public readonly struct CmzBlockRecord
    {
        public readonly int WorldX;
        public readonly int WorldY;
        public readonly int WorldZ;
        public readonly CmzBlockType BlockType;
        public readonly int RawBlockId;

        public CmzBlockRecord(int worldX, int worldY, int worldZ, CmzBlockType blockType, int rawBlockId)
        {
            WorldX = worldX;
            WorldY = worldY;
            WorldZ = worldZ;
            BlockType = blockType;
            RawBlockId = rawBlockId;
        }

        public static CmzBlockRecord FromDeltaEntry(int chunkX, int chunkZ, int entry)
        {
            int rawBlockId = (entry >> 24) & 255;
            int localX = (entry >> 16) & 15;
            int localY = (entry >> 8) & 127;
            int localZ = entry & 15;

            CmzBlockType blockType;
            if (Enum.IsDefined(typeof(CmzBlockType), rawBlockId))
                blockType = (CmzBlockType)rawBlockId;
            else
                blockType = CmzBlockType.Uninitialized;

            return new CmzBlockRecord(
                chunkX + localX,
                localY - 64,
                chunkZ + localZ,
                blockType,
                rawBlockId);
        }
    }
}
/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using CMZToMCWorldConverter.Configuration;
using System.Collections.Generic;
using System;

namespace CMZToMCWorldConverter.Minecraft
{
    /// <summary>
    /// Accumulates one Minecraft Java chunk and converts it into modern Anvil chunk NBT.
    /// </summary>
    internal sealed class MinecraftChunkBuilder
    {
        #region Fields

        private readonly Dictionary<int, MinecraftSectionBuilder> _sections = new Dictionary<int, MinecraftSectionBuilder>();
        private readonly MinecraftOutputConfig _config;

        #endregion

        #region Properties

        public int ChunkX { get; }
        public int ChunkZ { get; }

        #endregion

        #region Construction

        public MinecraftChunkBuilder(int chunkX, int chunkZ, MinecraftOutputConfig config)
        {
            ChunkX = chunkX;
            ChunkZ = chunkZ;
            _config = config;
        }

        private int GetMinimumSectionY()
        {
            if (_sections.Count == 0)
                return 0;

            int min = int.MaxValue;
            foreach (int sectionY in _sections.Keys)
            {
                if (sectionY < min)
                    min = sectionY;
            }

            return min;
        }
        #endregion

        #region Block Placement

        public void SetBlock(int sectionY, int localX, int localY, int localZ, string blockState)
        {
            if (!_sections.TryGetValue(sectionY, out MinecraftSectionBuilder section))
            {
                section = new MinecraftSectionBuilder(sectionY, _config.DefaultBiome);
                _sections.Add(sectionY, section);
            }

            section.SetBlock(localX, localY, localZ, blockState);
        }
        #endregion

        #region NBT

        public NbtCompoundTag ToNbt()
        {
            var root = new NbtCompoundTag();
            root.AddInt("DataVersion", _config.DataVersion);
            root.AddInt("xPos", ChunkX);
            root.AddInt("yPos", -4);
            root.AddInt("zPos", ChunkZ);
            root.AddLong("LastUpdate", 0);
            root.AddLong("InhabitedTime", 0);
            root.AddString("Status", _config.ChunkStatus);
            root.AddByte("isLightOn", false);

            var sectionsList = new NbtListTag(Nbt.Compound);
            List<int> sectionYs = new List<int>(_sections.Keys);
            sectionYs.Sort();
            for (int i = 0; i < sectionYs.Count; i++)
                sectionsList.Add(_sections[sectionYs[i]].ToNbt());

            root.Add("sections", sectionsList);

            var blockEntities = new NbtListTag(Nbt.Compound);
            root.Add("block_entities", blockEntities);

            var entities = new NbtListTag(Nbt.Compound);
            root.Add("entities", entities);

            var heightmaps = new NbtCompoundTag();
            long[] emptyHeightmap = new long[36];
            heightmaps.AddLongArray("MOTION_BLOCKING", emptyHeightmap);
            heightmaps.AddLongArray("WORLD_SURFACE", emptyHeightmap);
            root.Add("Heightmaps", heightmaps);

            return root;
        }
        #endregion
    }

    /// <summary>
    /// Accumulates one 16x16x16 Minecraft section and writes block_states/biomes palette data.
    /// </summary>
    internal sealed class MinecraftSectionBuilder
    {
        #region Fields

        private readonly int _sectionY;
        private readonly string _defaultBiome;
        private readonly string[] _blocks = new string[4096];

        #endregion

        #region Construction

        public MinecraftSectionBuilder(int sectionY, string defaultBiome)
        {
            _sectionY = sectionY;
            _defaultBiome = string.IsNullOrWhiteSpace(defaultBiome) ? "minecraft:plains" : defaultBiome;
        }
        #endregion

        #region Block Placement

        public void SetBlock(int localX, int localY, int localZ, string blockState)
        {
            int index = GetIndex(localX, localY, localZ);
            _blocks[index] = string.IsNullOrWhiteSpace(blockState) ? "minecraft:air" : blockState;
        }
        #endregion

        #region NBT

        public NbtCompoundTag ToNbt()
        {
            var section = new NbtCompoundTag();
            section.AddByte("Y", unchecked((byte)_sectionY));
            section.Add("block_states", BuildBlockStatesNbt());
            section.Add("biomes", BuildBiomesNbt());
            return section;
        }

        private NbtCompoundTag BuildBlockStatesNbt()
        {
            var blockStates = new NbtCompoundTag();
            Dictionary<string, int> paletteIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            List<string> palette = new List<string>();
            int[] indices = new int[4096];

            for (int i = 0; i < _blocks.Length; i++)
            {
                string state = _blocks[i] ?? "minecraft:air";
                if (!paletteIndex.TryGetValue(state, out int index))
                {
                    index = palette.Count;
                    paletteIndex.Add(state, index);
                    palette.Add(state);
                }

                indices[i] = index;
            }

            var paletteList = new NbtListTag(Nbt.Compound);
            for (int i = 0; i < palette.Count; i++)
                paletteList.Add(MinecraftBlockState.ToPaletteEntry(palette[i]));

            blockStates.Add("palette", paletteList);

            if (palette.Count > 1)
                blockStates.AddLongArray("data", PackPaddedLongArray(indices, Math.Max(4, RequiredBits(palette.Count - 1))));

            return blockStates;
        }

        private NbtCompoundTag BuildBiomesNbt()
        {
            var biomes = new NbtCompoundTag();
            var palette = new NbtListTag(Nbt.String);
            palette.Add(new NbtStringTag(_defaultBiome));
            biomes.Add("palette", palette);
            return biomes;
        }
        #endregion

        #region Packing

        private static long[] PackPaddedLongArray(int[] values, int bitsPerValue)
        {
            int valuesPerLong = 64 / bitsPerValue;
            if (valuesPerLong <= 0)
                valuesPerLong = 1;

            int longCount = (values.Length + valuesPerLong - 1) / valuesPerLong;
            long[] packed = new long[longCount];
            ulong mask = bitsPerValue == 64 ? ulong.MaxValue : ((1UL << bitsPerValue) - 1UL);

            for (int i = 0; i < values.Length; i++)
            {
                int longIndex = i / valuesPerLong;
                int valueIndex = i % valuesPerLong;
                int startBit = valueIndex * bitsPerValue;
                ulong value = ((ulong)values[i]) & mask;
                packed[longIndex] = unchecked((long)(((ulong)packed[longIndex]) | (value << startBit)));
            }

            return packed;
        }

        private static int RequiredBits(int maxValue)
        {
            int bits = 0;
            do
            {
                bits++;
                maxValue >>= 1;
            }
            while (maxValue > 0);
            return bits;
        }

        private static int GetIndex(int localX, int localY, int localZ)
        {
            return (localY * 256) + (localZ * 16) + localX;
        }
        #endregion
    }
}
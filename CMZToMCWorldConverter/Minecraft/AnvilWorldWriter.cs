/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using CMZToMCWorldConverter.Configuration;
using System.Collections.Generic;
using System.IO;
using System;

namespace CMZToMCWorldConverter.Minecraft
{
    /// <summary>
    /// Builds and writes a Minecraft Java Anvil world folder.
    /// </summary>
    public sealed class AnvilWorldWriter
    {
        #region Fields

        private readonly string _worldFolder;
        private readonly MinecraftOutputConfig _config;
        private readonly Dictionary<ChunkKey, MinecraftChunkBuilder> _chunks = new Dictionary<ChunkKey, MinecraftChunkBuilder>();

        private bool _prepared;
        private bool _metadataWritten;
        private long _chunksFlushed;

        #endregion

        #region Properties

        /// <summary>
        /// Total Minecraft chunks written or currently queued.
        /// </summary>
        public long ChunkCount { get { return _chunksFlushed + _chunks.Count; } }

        /// <summary>
        /// Minecraft chunks currently held in memory and waiting to be flushed.
        /// </summary>
        public int QueuedChunkCount { get { return _chunks.Count; } }

        /// <summary>
        /// Minecraft chunks already flushed to .mca files.
        /// </summary>
        public long ChunksFlushed { get { return _chunksFlushed; } }

        public long BlocksSet { get; private set; }

        #endregion

        #region Construction

        public AnvilWorldWriter(string worldFolder, MinecraftOutputConfig config)
        {
            _worldFolder = Path.GetFullPath(worldFolder);
            _config = config;
        }
        #endregion

        #region World Building

        public void PrepareOutputFolder()
        {
            if (_prepared)
                return;

            if (_config.ClearOutputFolder && Directory.Exists(_worldFolder))
                Directory.Delete(_worldFolder, true);

            Directory.CreateDirectory(_worldFolder);
            Directory.CreateDirectory(Path.Combine(_worldFolder, "region"));
            _prepared = true;
        }

        public void SetBlock(int worldX, int worldY, int worldZ, string blockState)
        {
            int chunkX = FloorDiv(worldX, 16);
            int chunkZ = FloorDiv(worldZ, 16);
            int localX = PositiveModulo(worldX, 16);
            int localY = PositiveModulo(worldY, 16);
            int localZ = PositiveModulo(worldZ, 16);
            int sectionY = FloorDiv(worldY, 16);

            var key = new ChunkKey(chunkX, chunkZ);
            if (!_chunks.TryGetValue(key, out MinecraftChunkBuilder chunk))
            {
                chunk = new MinecraftChunkBuilder(chunkX, chunkZ, _config);
                _chunks.Add(key, chunk);
            }

            chunk.SetBlock(sectionY, localX, localY, localZ, blockState);
            BlocksSet++;
        }
        #endregion

        #region Writing

        public void WriteWorldMetadata()
        {
            if (_metadataWritten)
                return;

            PrepareOutputFolder();
            WriteLevelDat();
            WriteWorldGenSettingsDat();
            WriteSessionLock();
            _metadataWritten = true;
        }

        public void FlushQueuedChunks()
        {
            if (_chunks.Count == 0)
                return;

            PrepareOutputFolder();
            RegionFileWriter.WriteChunks(Path.Combine(_worldFolder, "region"), _chunks.Values);
            _chunksFlushed += _chunks.Count;
            _chunks.Clear();
        }

        public void Save()
        {
            WriteWorldMetadata();
            FlushQueuedChunks();
        }

        private void WriteLevelDat()
        {
            var root = new NbtCompoundTag();
            var data = new NbtCompoundTag();

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            data.AddInt("DataVersion", _config.DataVersion);
            data.AddLong("RandomSeed", _config.Seed);
            data.AddString("LevelName", _config.WorldName);
            data.AddInt("version", 19133);
            data.AddInt("GameType", _config.CreativeMode ? 1 : 0);
            data.AddInt("previousGameType", _config.CreativeMode ? 1 : 0);
            data.AddByte("MapFeatures", true);
            data.AddByte("hardcore", false);
            data.AddByte("allowCommands", _config.AllowCommands);
            data.AddByte("initialized", true);
            data.AddByte("Difficulty", (byte)1);
            data.AddByte("DifficultyLocked", false);
            data.AddInt("SpawnX", _config.SpawnX);
            data.AddInt("SpawnY", _config.SpawnY);
            data.AddInt("SpawnZ", _config.SpawnZ);
            data.AddFloat("SpawnAngle", 0.0f);
            data.AddLong("Time", 0);
            data.AddLong("DayTime", 0);
            data.AddLong("LastPlayed", nowMs);
            data.AddLong("SizeOnDisk", 0);
            data.AddInt("clearWeatherTime", 0);
            data.AddByte("raining", false);
            data.AddInt("rainTime", 0);
            data.AddByte("thundering", false);
            data.AddInt("thunderTime", 0);
            data.AddByte("WasModded", false);
            data.AddByte("commandsInitialized", true);

            data.AddDouble("BorderCenterX", 0.0);
            data.AddDouble("BorderCenterZ", 0.0);
            data.AddDouble("BorderSize", 59999968.0);
            data.AddLong("BorderSizeLerpTime", 0);
            data.AddDouble("BorderSizeLerpTarget", 59999968.0);
            data.AddDouble("BorderSafeZone", 5.0);
            data.AddDouble("BorderDamagePerBlock", 0.2);
            data.AddDouble("BorderWarningBlocks", 5.0);
            data.AddDouble("BorderWarningTime", 15.0);

            data.Add("Version", BuildVersionNbt());
            data.Add("GameRules", BuildGameRulesNbt());
            data.Add("DataPacks", BuildDataPacksNbt());
            data.Add("WorldGenSettings", BuildWorldGenSettingsNbt());
            data.Add("enabled_features", BuildEnabledFeaturesNbt());
            data.Add("ServerBrands", BuildServerBrandsNbt());

            root.Add("Data", data);

            byte[] level = Nbt.WriteGZip(string.Empty, root);
            File.WriteAllBytes(Path.Combine(_worldFolder, "level.dat"), level);
        }

        private NbtCompoundTag BuildVersionNbt()
        {
            var version = new NbtCompoundTag();
            version.AddString("Name", GetVersionName(_config.DataVersion));
            version.AddInt("Id", _config.DataVersion);
            version.AddString("Series", "main");
            version.AddByte("Snapshot", false);
            return version;
        }

        private static string GetVersionName(int dataVersion)
        {
            if (dataVersion == 3465)
                return "1.20.1";
            if (dataVersion == 3463)
                return "1.20";
            if (dataVersion == 3337)
                return "1.19.4";
            return "CMZToMCWorldConverter";
        }

        private static NbtCompoundTag BuildGameRulesNbt()
        {
            var gameRules = new NbtCompoundTag();
            gameRules.AddString("doDaylightCycle", "false");
            gameRules.AddString("doWeatherCycle", "false");
            gameRules.AddString("doMobSpawning", "false");
            gameRules.AddString("doFireTick", "false");
            gameRules.AddString("keepInventory", "true");
            return gameRules;
        }

        private static NbtCompoundTag BuildDataPacksNbt()
        {
            var dataPacks = new NbtCompoundTag();

            var enabled = new NbtListTag(Nbt.String);
            enabled.Add(new NbtStringTag("vanilla"));
            dataPacks.Add("Enabled", enabled);

            var disabled = new NbtListTag(Nbt.String);
            dataPacks.Add("Disabled", disabled);

            return dataPacks;
        }

        private static NbtListTag BuildEnabledFeaturesNbt()
        {
            var enabledFeatures = new NbtListTag(Nbt.String);
            enabledFeatures.Add(new NbtStringTag("minecraft:vanilla"));
            return enabledFeatures;
        }

        private static NbtListTag BuildServerBrandsNbt()
        {
            var serverBrands = new NbtListTag(Nbt.String);
            serverBrands.Add(new NbtStringTag("vanilla"));
            return serverBrands;
        }

        private NbtCompoundTag BuildWorldGenSettingsNbt()
        {
            var worldGen = new NbtCompoundTag();
            worldGen.AddLong("seed", _config.Seed);
            worldGen.AddByte("generate_features", false);
            worldGen.AddByte("bonus_chest", false);

            var dimensions = new NbtCompoundTag();
            dimensions.Add("minecraft:overworld", BuildNoiseDimension("minecraft:overworld", "minecraft:overworld", "minecraft:multi_noise", "minecraft:overworld"));
            dimensions.Add("minecraft:the_nether", BuildNoiseDimension("minecraft:the_nether", "minecraft:nether", "minecraft:multi_noise", "minecraft:nether"));
            dimensions.Add("minecraft:the_end", BuildNoiseDimension("minecraft:the_end", "minecraft:end", "minecraft:the_end", null));
            worldGen.Add("dimensions", dimensions);

            return worldGen;
        }

        private static NbtCompoundTag BuildNoiseDimension(string dimensionType, string generatorSettings, string biomeSourceType, string biomeSourcePreset)
        {
            var dimension = new NbtCompoundTag();
            dimension.AddString("type", dimensionType);

            var generator = new NbtCompoundTag();
            generator.AddString("type", "minecraft:noise");
            generator.AddString("settings", generatorSettings);

            var biomeSource = new NbtCompoundTag();
            biomeSource.AddString("type", biomeSourceType);
            if (!string.IsNullOrWhiteSpace(biomeSourcePreset))
                biomeSource.AddString("preset", biomeSourcePreset);

            generator.Add("biome_source", biomeSource);
            dimension.Add("generator", generator);

            return dimension;
        }


        private void WriteWorldGenSettingsDat()
        {
            try
            {
                string dataFolder = Path.Combine(_worldFolder, "data", "minecraft");
                Directory.CreateDirectory(dataFolder);

                byte[] worldGen = Nbt.WriteGZip(string.Empty, BuildWorldGenSettingsNbt());
                File.WriteAllBytes(Path.Combine(dataFolder, "world_gen_settings.dat"), worldGen);
            }
            catch (Exception ex)
            {
                Console.WriteLine("WARNING: could not write data/minecraft/world_gen_settings.dat: " + ex.Message);
            }
        }

        private void WriteSessionLock()
        {
            byte[] bytes;
            using (MemoryStream ms = new MemoryStream())
            using (BigEndianBinaryWriter writer = new BigEndianBinaryWriter(ms))
            {
                writer.WriteInt64(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                bytes = ms.ToArray();
            }

            File.WriteAllBytes(Path.Combine(_worldFolder, "session.lock"), bytes);
        }
        #endregion

        #region Coordinate Helpers

        internal static int FloorDiv(int value, int divisor)
        {
            int result = value / divisor;
            int remainder = value % divisor;
            if (remainder != 0 && ((remainder < 0) != (divisor < 0)))
                result--;
            return result;
        }

        internal static int PositiveModulo(int value, int divisor)
        {
            int result = value % divisor;
            return result < 0 ? result + divisor : result;
        }
        #endregion
    }

    internal readonly struct ChunkKey : IEquatable<ChunkKey>
    {
        public readonly int ChunkX;
        public readonly int ChunkZ;

        public ChunkKey(int chunkX, int chunkZ)
        {
            ChunkX = chunkX;
            ChunkZ = chunkZ;
        }

        public bool Equals(ChunkKey other) { return ChunkX == other.ChunkX && ChunkZ == other.ChunkZ; }
        public override bool Equals(object obj) { return obj is ChunkKey other && Equals(other); }
        public override int GetHashCode() { return (ChunkX * 397) ^ ChunkZ; }
    }
}
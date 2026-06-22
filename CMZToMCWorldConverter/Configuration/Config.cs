/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using CMZToMCWorldConverter.CastleMinerZ;
using System.Text.Json;
using System.IO;
using System;

namespace CMZToMCWorldConverter.Configuration
{
    /// <summary>
    /// Root JSON configuration for CMZ to Minecraft world conversion.
    /// </summary>
    public sealed class ConverterConfig
    {
        #region Paths

        public string InputCmzWorldFolder { get; set; }
        public string OutputMinecraftWorld { get; set; }
        public string ReverseBlockMap { get; set; } = "reverse-block-map.json";

        #endregion

        #region Nested Config Sections

        public CastleMinerZConfig CastleMinerZ { get; set; } = new CastleMinerZConfig();
        public MinecraftOutputConfig Minecraft { get; set; } = new MinecraftOutputConfig();
        public PlacementConfig Placement { get; set; } = new PlacementConfig();
        public ConversionBehaviorConfig Conversion { get; set; } = new ConversionBehaviorConfig();

        #endregion

        #region Runtime State

        public string ConfigDirectory { get; private set; }

        #endregion

        #region Loading / Validation

        public static ConverterConfig Load(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string json = File.ReadAllText(fullPath);

            var config = JsonSerializer.Deserialize<ConverterConfig>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            }) ?? throw new InvalidOperationException("Could not read config file.");
            config.ConfigDirectory = Path.GetDirectoryName(fullPath) ?? Directory.GetCurrentDirectory();
            config.ValidateAndNormalize();
            return config;
        }

        private void ValidateAndNormalize()
        {
            if (string.IsNullOrWhiteSpace(InputCmzWorldFolder))
                throw new InvalidOperationException("Config value InputCmzWorldFolder is required.");
            if (string.IsNullOrWhiteSpace(OutputMinecraftWorld))
                throw new InvalidOperationException("Config value OutputMinecraftWorld is required.");

            InputCmzWorldFolder = MakeFullPath(InputCmzWorldFolder);
            OutputMinecraftWorld = MakeFullPath(OutputMinecraftWorld);
            ReverseBlockMap = MakeFullPath(ReverseBlockMap);

            if (!Directory.Exists(InputCmzWorldFolder))
                throw new DirectoryNotFoundException("CMZ world folder was not found: " + InputCmzWorldFolder);
            if (!File.Exists(ReverseBlockMap))
                throw new FileNotFoundException("Reverse block map file was not found.", ReverseBlockMap);

            if (CastleMinerZ == null)
                CastleMinerZ = new CastleMinerZConfig();
            if (Minecraft == null)
                Minecraft = new MinecraftOutputConfig();
            if (Placement == null)
                Placement = new PlacementConfig();
            if (Conversion == null)
                Conversion = new ConversionBehaviorConfig();
            if (CastleMinerZ.VerticalMapping == null)
                CastleMinerZ.VerticalMapping = new VerticalMappingConfig();

            if (CastleMinerZ.VerticalMapping.CmzY < -64 || CastleMinerZ.VerticalMapping.CmzY > 63)
                throw new InvalidOperationException("CastleMinerZ.VerticalMapping.CmzY must be between -64 and 63.");

            if (Minecraft.DataVersion <= 0)
                throw new InvalidOperationException("Minecraft.DataVersion must be a positive Minecraft Java data version.");
            if (Minecraft.WorldName == null)
                Minecraft.WorldName = "Converted CMZ World";
            if (Minecraft.DefaultBiome == null)
                Minecraft.DefaultBiome = "minecraft:plains";
            if (Minecraft.ChunkStatus == null)
                Minecraft.ChunkStatus = "minecraft:full";

            if (Conversion.MaxQueuedMinecraftChunks <= 0)
                Conversion.MaxQueuedMinecraftChunks = 256;

            CastleMinerZ.ResolvedSaveDeviceKey = CmzSaveDevice.ResolveSaveDeviceKey(InputCmzWorldFolder, CastleMinerZ, out string keyDescription);
            CastleMinerZ.ResolvedSaveDeviceKeyDescription = keyDescription;
        }

        private string MakeFullPath(string path)
        {
            if (Path.IsPathRooted(path))
                return Path.GetFullPath(path);

            return Path.GetFullPath(Path.Combine(ConfigDirectory ?? Directory.GetCurrentDirectory(), path));
        }

        #endregion
    }

    /// <summary>
    /// CMZ input and SaveDevice settings.
    /// </summary>
    public sealed class CastleMinerZConfig
    {
        public VerticalMappingConfig VerticalMapping { get; set; } = new VerticalMappingConfig();

        public bool InferSaveDeviceSteamIdFromInputPath { get; set; } = true;
        public string SaveDeviceSteamId { get; set; } = "";
        public bool UseCommonSaveDeviceKey { get; set; } = false;
        public bool AllowRawChunkFiles { get; set; } = true;

        internal byte[] ResolvedSaveDeviceKey { get; set; }
        internal string ResolvedSaveDeviceKeyDescription { get; set; }
    }

    /// <summary>
    /// Direct Y mapping from CMZ coordinates into Minecraft coordinates.
    /// </summary>
    /// <remarks>
    /// Example: CmzY=-64 and MinecraftY=60 means CMZ Y -64..63 becomes Minecraft Y 60..187.
    /// </remarks>
    public sealed class VerticalMappingConfig
    {
        public int CmzY { get; set; } = -64;
        public int MinecraftY { get; set; } = 0;

        internal int OffsetToMinecraft { get { return MinecraftY - CmzY; } }
    }

    /// <summary>
    /// Minecraft output world settings.
    /// </summary>
    public sealed class MinecraftOutputConfig
    {
        public string WorldName { get; set; } = "Converted CMZ World";
        public int DataVersion { get; set; } = 3700;
        public string ChunkStatus { get; set; } = "minecraft:full";
        public string DefaultBiome { get; set; } = "minecraft:plains";
        public int SpawnX { get; set; } = 8;
        public int SpawnY { get; set; } = 80;
        public int SpawnZ { get; set; } = -8;
        public bool CreativeMode { get; set; } = true;
        public bool AllowCommands { get; set; } = true;
        public long Seed { get; set; } = 0;
        public bool ClearOutputFolder { get; set; } = true;
    }

    /// <summary>
    /// Optional horizontal placement offset applied to Minecraft output coordinates.
    /// </summary>
    public sealed class PlacementConfig
    {
        public int OffsetX { get; set; } = 0;
        public int OffsetZ { get; set; } = 0;
    }

    /// <summary>
    /// Conversion behavior switches.
    /// </summary>
    public sealed class ConversionBehaviorConfig
    {
        public bool SkipAirBlocks { get; set; } = true;
        public bool SkipUnknownBlocks { get; set; } = false;
        public bool SkipUnreadableChunks { get; set; } = true;
        public bool WriteUnmappedReport { get; set; } = true;

        /// <summary>
        /// Maximum queued Minecraft chunks held in memory before streaming them to .mca files.
        /// Lower values reduce memory usage during very large conversions.
        /// </summary>
        public int MaxQueuedMinecraftChunks { get; set; } = 256;
    }
}
/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using CMZToMCWorldConverter.CastleMinerZ;
using System.Collections.Generic;
using System.Text.Json;
using System.IO;
using System;

namespace CMZToMCWorldConverter.Mapping
{
    /// <summary>
    /// Maps CastleMiner Z block enum names into Minecraft Java block-state strings.
    /// </summary>
    public sealed class ReverseBlockMap
    {
        #region Fields

        private readonly Dictionary<string, string> _mappings;
        private readonly Dictionary<int, string> _idMappings;
        private readonly string _defaultBlock;
        private readonly string[] _cmzBlockNames;

        #endregion

        #region Reporting

        public HashSet<string> UnmappedBlocks { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        #endregion

        #region Construction

        private ReverseBlockMap(Dictionary<string, string> mappings, Dictionary<int, string> idMappings, string defaultBlock)
        {
            _mappings = mappings ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _idMappings = idMappings ?? new Dictionary<int, string>();
            _defaultBlock = string.IsNullOrWhiteSpace(defaultBlock) ? "minecraft:air" : defaultBlock.Trim();
            _cmzBlockNames = BuildCmzBlockNameCache();
        }
        #endregion

        #region Loading

        public static ReverseBlockMap Load(string path)
        {
            string json = File.ReadAllText(path);
            var model = JsonSerializer.Deserialize<ReverseBlockMapFile>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            }) ?? throw new InvalidOperationException("Could not read reverse block map.");
            var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var idMappings = new Dictionary<int, string>();

            if (model.Mappings != null)
            {
                foreach (KeyValuePair<string, string> kvp in model.Mappings)
                {
                    if (string.IsNullOrWhiteSpace(kvp.Key))
                        continue;

                    string key = kvp.Key.Trim();
                    string value = NormalizeMinecraftBlockState(kvp.Value);
                    normalized[key] = value;

                    if (TryResolveBlockId(key, out int rawId))
                        idMappings[rawId] = value;
                }
            }

            return new ReverseBlockMap(normalized, idMappings, NormalizeMinecraftBlockState(model.DefaultBlock));
        }
        #endregion

        #region Mapping

        public string Resolve(CmzBlockType blockType, int rawBlockId)
        {
            if (_idMappings.TryGetValue(rawBlockId, out string mapped))
                return mapped;

            string enumName = GetCachedBlockName(blockType, rawBlockId);
            if (_mappings.TryGetValue(enumName, out mapped))
                return mapped;

            string rawKey = rawBlockId.ToString();
            if (_mappings.TryGetValue(rawKey, out mapped))
                return mapped;

            UnmappedBlocks.Add(enumName + " (id " + rawBlockId + ")");
            return _defaultBlock;
        }

        private string GetCachedBlockName(CmzBlockType blockType, int rawBlockId)
        {
            if (rawBlockId >= 0 && rawBlockId < _cmzBlockNames.Length && _cmzBlockNames[rawBlockId] != null)
                return _cmzBlockNames[rawBlockId];

            return blockType == CmzBlockType.Uninitialized ? "Uninitialized" : blockType.ToString();
        }

        private static bool TryResolveBlockId(string key, out int rawId)
        {
            if (int.TryParse(key, out rawId))
                return rawId >= 0 && rawId <= 255;

            if (Enum.TryParse(key, true, out CmzBlockType type))
            {
                rawId = (int)type;
                return rawId >= 0 && rawId <= 255;
            }

            rawId = 0;
            return false;
        }

        private static string[] BuildCmzBlockNameCache()
        {
            string[] names = new string[256];
            Array values = Enum.GetValues(typeof(CmzBlockType));
            for (int i = 0; i < values.Length; i++)
            {
                CmzBlockType type = (CmzBlockType)values.GetValue(i);
                int rawId = (int)type;
                if (rawId >= 0 && rawId < names.Length)
                    names[rawId] = type.ToString();
            }

            return names;
        }

        private static string NormalizeMinecraftBlockState(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "minecraft:air";

            value = value.Trim();
            if (value.IndexOf(':') < 0)
                value = "minecraft:" + value;

            return value;
        }
        #endregion

        #region JSON Model

        private sealed class ReverseBlockMapFile
        {
            public string DefaultBlock { get; set; } = "minecraft:air";
            public Dictionary<string, string> Mappings { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        #endregion
    }
}
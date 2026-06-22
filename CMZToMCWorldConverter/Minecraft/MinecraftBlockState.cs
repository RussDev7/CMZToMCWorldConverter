/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using System.Collections.Generic;
using System;

namespace CMZToMCWorldConverter.Minecraft
{
    /// <summary>
    /// Converts simple Minecraft block-state strings into palette NBT entries.
    /// </summary>
    /// <remarks>
    /// Supported syntax:
    /// minecraft:oak_log
    /// minecraft:oak_log[axis=y]
    /// minecraft:oak_door[facing=north,half=lower,hinge=left,open=false,powered=false]
    /// </remarks>
    internal static class MinecraftBlockState
    {
        public static NbtCompoundTag ToPaletteEntry(string blockState)
        {
            Parse(blockState, out string name, out Dictionary<string, string> properties);

            var compound = new NbtCompoundTag();
            compound.AddString("Name", name);

            if (properties.Count > 0)
            {
                var props = new NbtCompoundTag();
                foreach (KeyValuePair<string, string> kvp in properties)
                    props.AddString(kvp.Key, kvp.Value);

                compound.Add("Properties", props);
            }

            return compound;
        }

        private static void Parse(string blockState, out string name, out Dictionary<string, string> properties)
        {
            properties = new Dictionary<string, string>(StringComparer.Ordinal);

            if (string.IsNullOrWhiteSpace(blockState))
            {
                name = "minecraft:air";
                return;
            }

            blockState = blockState.Trim();
            int bracket = blockState.IndexOf('[');
            if (bracket < 0)
            {
                name = NormalizeName(blockState);
                return;
            }

            name = NormalizeName(blockState.Substring(0, bracket));

            int end = blockState.LastIndexOf(']');
            if (end <= bracket)
                return;

            string propText = blockState.Substring(bracket + 1, end - bracket - 1);
            string[] parts = propText.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                int equals = part.IndexOf('=');
                if (equals <= 0)
                    continue;

                string key = part.Substring(0, equals).Trim();
                string value = part.Substring(equals + 1).Trim();
                if (key.Length > 0 && value.Length > 0)
                    properties[key] = value;
            }
        }

        private static string NormalizeName(string name)
        {
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0)
                return "minecraft:air";
            if (name.IndexOf(':') < 0)
                return "minecraft:" + name;
            return name;
        }
    }
}
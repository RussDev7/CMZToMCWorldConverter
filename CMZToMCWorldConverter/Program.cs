/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using CMZToMCWorldConverter.Configuration;
using CMZToMCWorldConverter.CastleMinerZ;
using CMZToMCWorldConverter.Minecraft;
using CMZToMCWorldConverter.Mapping;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System;

namespace CMZToMCWorldConverter
{
    internal static class Program
    {
        #region Entry Point

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length < 1)
                {
                    PrintUsage();
                    return 1;
                }

                string configPath = args[0];
                ConverterConfig config = ConverterConfig.Load(configPath);
                ReverseBlockMap blockMap = ReverseBlockMap.Load(config.ReverseBlockMap);
                var cmzReader = new CmzWorldReader(
                    config.InputCmzWorldFolder,
                    config.CastleMinerZ.ResolvedSaveDeviceKey,
                    config.CastleMinerZ.AllowRawChunkFiles);
                var mcWriter = new AnvilWorldWriter(config.OutputMinecraftWorld, config.Minecraft);

                List<CmzChunkFile> chunkFiles = cmzReader.GetChunkFiles().OrderBy(c => c.ChunkZ).ThenBy(c => c.ChunkX).ToList();
                bool streamingFlushEnabled = CanFlushDuringConversion(config);

                Console.WriteLine("CMZ to Minecraft world conversion");
                Console.WriteLine("Input CMZ world:        " + config.InputCmzWorldFolder);
                Console.WriteLine("Output Minecraft world: " + config.OutputMinecraftWorld);
                Console.WriteLine("Reverse block map:      " + config.ReverseBlockMap);
                Console.WriteLine("CMZ chunk files:        " + chunkFiles.Count);
                Console.WriteLine("SaveDevice key:         " + config.CastleMinerZ.ResolvedSaveDeviceKeyDescription);
                Console.WriteLine($"Y mapping:              CMZ Y {config.CastleMinerZ.VerticalMapping.CmzY} -> Minecraft Y {config.CastleMinerZ.VerticalMapping.MinecraftY}");
                Console.WriteLine("Skip air blocks:        " + config.Conversion.SkipAirBlocks);
                Console.WriteLine("Chunk flush limit:      " + config.Conversion.MaxQueuedMinecraftChunks + (streamingFlushEnabled ? " queued MC chunks" : " queued MC chunks (disabled because placement offset is not chunk-aligned)"));
                Console.WriteLine();

                mcWriter.PrepareOutputFolder();
                mcWriter.WriteWorldMetadata();

                var stats = new ConversionStats();
                Stopwatch sw = Stopwatch.StartNew();

                for (int i = 0; i < chunkFiles.Count; i++)
                {
                    CmzChunkFile file = chunkFiles[i];
                    CmzChunkDelta chunk;

                    try
                    {
                        chunk = cmzReader.ReadChunk(file);
                    }
                    catch (Exception ex) when (config.Conversion.SkipUnreadableChunks)
                    {
                        stats.ReadErrors++;
                        Console.WriteLine($"WARNING: skipped unreadable CMZ chunk {file}: {ex.Message}");
                        continue;
                    }

                    ConvertChunk(config, blockMap, chunk, mcWriter, stats);
                    stats.ChunksConverted++;

                    if (streamingFlushEnabled && mcWriter.QueuedChunkCount >= config.Conversion.MaxQueuedMinecraftChunks)
                        mcWriter.FlushQueuedChunks();

                    if ((i + 1) % 25 == 0 || i + 1 == chunkFiles.Count)
                    {
                        Console.WriteLine($"Progress: {i + 1}/{chunkFiles.Count} CMZ chunks, MC chunks written {mcWriter.ChunksFlushed:n0}, queued {mcWriter.QueuedChunkCount:n0}, blocks converted {stats.BlocksConverted:n0}");
                    }
                }

                mcWriter.Save();
                sw.Stop();

                Console.WriteLine();
                Console.WriteLine("Conversion complete.");
                Console.WriteLine("Elapsed:              " + sw.Elapsed);
                Console.WriteLine("CMZ chunks converted: " + stats.ChunksConverted);
                Console.WriteLine("Read-error chunks:    " + stats.ReadErrors);
                Console.WriteLine("Blocks converted:     " + stats.BlocksConverted.ToString("n0"));
                Console.WriteLine("Air blocks skipped:   " + stats.AirBlocksSkipped.ToString("n0"));
                Console.WriteLine("Unknown blocks:       " + stats.UnknownBlocks.ToString("n0"));
                Console.WriteLine("MC chunks written:    " + mcWriter.ChunkCount.ToString("n0"));

                if (config.Conversion.WriteUnmappedReport && blockMap.UnmappedBlocks.Count > 0)
                {
                    string unmappedPath = Path.Combine(config.OutputMinecraftWorld, "cmz-to-mc-world.unmapped.txt");
                    Directory.CreateDirectory(config.OutputMinecraftWorld);
                    File.WriteAllLines(unmappedPath, blockMap.UnmappedBlocks.OrderBy(x => x));
                    Console.WriteLine();
                    Console.WriteLine($"WARNING: {blockMap.UnmappedBlocks.Count} CMZ block types were unmapped.");
                    Console.WriteLine("Unmapped report: " + unmappedPath);
                }

                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR:");
                Console.Error.WriteLine(ex.ToString());
                return 2;
            }
        }
        #endregion

        #region Conversion

        private static void ConvertChunk(
            ConverterConfig config,
            ReverseBlockMap blockMap,
            CmzChunkDelta chunk,
            AnvilWorldWriter mcWriter,
            ConversionStats stats)
        {
            foreach (CmzBlockRecord record in chunk.Blocks)
            {
                string mcBlock = blockMap.Resolve(record.BlockType, record.RawBlockId);

                if (config.Conversion.SkipUnknownBlocks && record.BlockType == CmzBlockType.Uninitialized)
                {
                    stats.UnknownBlocks++;
                    continue;
                }

                if (config.Conversion.SkipAirBlocks && string.Equals(mcBlock, "minecraft:air", StringComparison.OrdinalIgnoreCase))
                {
                    stats.AirBlocksSkipped++;
                    continue;
                }

                int mcX = record.WorldX + config.Placement.OffsetX;
                int mcY = record.WorldY + config.CastleMinerZ.VerticalMapping.OffsetToMinecraft;
                int mcZ = record.WorldZ + config.Placement.OffsetZ;

                mcWriter.SetBlock(mcX, mcY, mcZ, mcBlock);
                stats.BlocksConverted++;
            }
        }

        private static bool CanFlushDuringConversion(ConverterConfig config)
        {
            // Streaming flushes assume each CMZ chunk maps cleanly to whole Minecraft chunks.
            // Non-16-aligned offsets can split one CMZ chunk into neighboring Minecraft chunks,
            // so keep everything queued in that special case to avoid writing partial chunks.
            return config.Placement.OffsetX % 16 == 0 && config.Placement.OffsetZ % 16 == 0;
        }
        #endregion

        #region Usage

        private static void PrintUsage()
        {
            Console.WriteLine("CMZToMCWorldConverter config.json");
            Console.WriteLine();
            Console.WriteLine("This converts CastleMiner Z native chunk .dat files into a Minecraft Java Anvil world folder.");
            Console.WriteLine("It exports saved/modified CMZ chunk data. Untouched procedural CMZ terrain is not reconstructed.");
        }
        #endregion
    }

    internal sealed class ConversionStats
    {
        public int  ChunksConverted;
        public int  ReadErrors;
        public long BlocksConverted;
        public long AirBlocksSkipped;
        public long UnknownBlocks;
    }
}
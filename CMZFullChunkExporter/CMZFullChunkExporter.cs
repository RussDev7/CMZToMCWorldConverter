/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using System.Collections.Generic;
using DNA.CastleMinerZ.Terrain;
using Microsoft.Xna.Framework;
using System.Reflection;
using DNA.CastleMinerZ;
using ModLoaderExt;
using System.Text;
using DNA.Input;
using ModLoader;
using System.IO;
using System;
using DNA;

using static ModLoader.LogSystem;

namespace CMZFullChunkExporter
{
    /// <summary>
    /// Hydrates CastleMiner Z saved chunk deltas by letting the game generate terrain,
    /// then exporting full raw 16 x 128 x 16 chunk payloads for CMZToMCWorldConverter.
    /// </summary>
    [Priority(Priority.Normal)]
    [RequiredDependencies("ModLoaderExtensions")]
    public class CMZFullChunkExporter : ModBase
    {
        #region Fields, constants, and help registration

        // Command dispatcher is owned by the mod instance; the export job is static because
        // command methods are static and CastleForge invokes them without an instance reference.
        private readonly  CommandDispatcher _dispatcher;

        private static    HydrationJob      _job;

        private const int MaxAroundPlayerValue = 1024;

        private static readonly (string command, string description)[] commands = new (string, string)[]
        {
            ("exportchunks",  "Export full CMZ chunks. Usage: /exportchunks existing|loaded|around <value>|status|cancel|help"),
            ("hydratechunks", "Alias for /exportchunks.")
        };
        #endregion

        #region Mod lifecycle

        /// <summary>
        /// Creates the mod, initializes the chat command dispatcher, and hooks game exit cleanup.
        /// </summary>
        public CMZFullChunkExporter() : base("CMZFullChunkExporter", new Version("0.1.0.0"))
        {
            _dispatcher = new CommandDispatcher(this);

            var game = CastleMinerZGame.Instance;
            if (game != null)
                game.Exiting += (s, e) => Shutdown();
        }

        /// <summary>
        /// Registers chat commands and adds the command help entry when the mod starts.
        /// </summary>
        public override void Start()
        {
            ChatInterceptor.RegisterHandler(raw => _dispatcher.TryInvoke(raw));
            HelpRegistry.Register(this.Name, commands);

            Log($"{MethodBase.GetCurrentMethod().DeclaringType.Namespace} loaded.");
            SendFeedback("CMZFullChunkExporter loaded. Use /exportchunks help.");
        }

        /// <summary>
        /// Advances the active export job once per game tick.
        /// </summary>
        public override void Tick(InputManager inputManager, GameTime gameTime)
        {
            try
            {
                if (_job != null)
                {
                    _job.Tick(gameTime);
                    if (_job.IsFinished)
                        _job = null;
                }
            }
            catch (Exception ex)
            {
                SendFeedback("ERROR: " + ex.Message);
                Log("ERROR: " + ex);
                _job = null;
            }
        }

        /// <summary>
        /// Cancels any active export job during game shutdown without teleporting the player back.
        /// </summary>
        public static void Shutdown()
        {
            try
            {
                _job?.Cancel(restoreOriginalPosition: false);
                _job = null;

                Log($"{MethodBase.GetCurrentMethod().DeclaringType.Namespace} shutdown complete.");
            }
            catch (Exception ex)
            {
                Log("Error shutting down CMZFullChunkExporter: " + ex);
            }
        }
        #endregion

        #region Command entry point and help text

        /// <summary>
        /// Handles /exportchunks and legacy hydrate aliases.
        /// </summary>
        [Command("/exportchunks")]
        [Command("/exportchunk")]
        [Command("/export")]
        [Command("/hydratechunks")]
        [Command("/hydrate")]
        private static void ExecuteExportChunks(string[] args)
        {
            string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "help";

            switch (sub)
            {
                case "help":
                case "?":
                    SendHelp();
                    return;

                case "existing":
                case "all":
                    StartExistingChunkExport();
                    return;

                case "loaded":
                case "current":
                    ExportCurrentLoadedWindow();
                    return;

                case "around":
                case "square":
                case "player":
                    StartAroundPlayerExport(args);
                    return;

                case "status":
                    if (_job == null)
                        SendFeedback("No active hydrate/export job.");
                    else
                        SendFeedback(_job.GetStatusLine());
                    return;

                case "cancel":
                case "stop":
                    if (_job == null)
                    {
                        SendFeedback("No active job to cancel.");
                        return;
                    }
                    _job.Cancel(restoreOriginalPosition: true);
                    _job = null;
                    SendFeedback("Job cancelled.");
                    return;

                default:
                    SendFeedback("Unknown option. Use /exportchunks help.");
                    return;
            }
        }

        /// <summary>
        /// Prints concise usage help to the in-game chat/feedback channel.
        /// </summary>
        private static void SendHelp()
        {
            SendFeedback("/exportchunks existing - visit saved chunk coords and export full raw chunks.");
            SendFeedback("/exportchunks loaded - export only the currently loaded 24x24 terrain window.");
            SendFeedback("/exportchunks around <value> - export a square around the player. 1=current chunk, 2=current+1 ring.");
            SendFeedback("/exportchunks status - show progress.");
            SendFeedback("/exportchunks cancel - stop and return to the original position.");
            SendFeedback("Alias: /hydratechunks");
            SendFeedback("Output can be used as CMZToMCWorldConverter input with AllowRawChunkFiles=true.");
        }
        #endregion

        #region Export command handlers

        /// <summary>
        /// Starts a teleporting export job for every source chunk file that existed before the run began.
        /// </summary>
        /// <remarks>
        /// The source chunk snapshot prevents the job from chasing newly generated neighbor chunks forever.
        /// </remarks>
        private static void StartExistingChunkExport()
        {
            if (_job != null)
            {
                SendFeedback("A job is already running. Use /exportchunks status or /exportchunks cancel.");
                return;
            }

            CastleMinerZGame game = CastleMinerZGame.Instance;
            BlockTerrain terrain = BlockTerrain.Instance;
            if (!ValidateReady(game, terrain))
                return;

            string savePath = GetCurrentWorldSavePath(game);
            if (string.IsNullOrEmpty(savePath) || !Directory.Exists(savePath))
            {
                SendFeedback("Could not find the active world save folder.");
                return;
            }

            List<IntVector3> targets = ChunkTargetReader.ReadTargetsFromWorldFolder(savePath);
            if (targets.Count == 0)
            {
                SendFeedback("No existing CMZ chunk .dat files were found in the active world folder.");
                return;
            }

            string outputFolder = CreateExportFolder(game, "ExistingChunks");
            TryCopyWorldInfo(savePath, outputFolder);

            HashSet<string> sourceSnapshot = ReadSourceChunkSnapshot(savePath);

            _job = new HydrationJob(game, targets, outputFolder, restoreOriginalPositionAfterFinish: true, sourceWorldFolder: savePath, originalSourceChunkFiles: sourceSnapshot);
            _job.Start("existing", targets.Count + " target chunk(s)");
        }

        /// <summary>
        /// Starts a teleporting export job for a square of chunks centered on the player.
        /// </summary>
        /// <remarks>
        /// Value semantics: 1 = current chunk only, 2 = current chunk plus one ring,
        /// 3 = current chunk plus two rings, and so on.
        /// </remarks>
        private static void StartAroundPlayerExport(string[] args)
        {
            if (_job != null)
            {
                SendFeedback("A job is already running. Use /exportchunks status or /exportchunks cancel.");
                return;
            }

            if (args.Length < 2 || !int.TryParse(args[1], out int value))
            {
                SendFeedback("Usage: /exportchunks around <value>");
                SendFeedback("Example: /exportchunks around 2 exports the current chunk plus 1 ring around it.");
                return;
            }

            if (value < 1 || value > MaxAroundPlayerValue)
            {
                SendFeedback("Around value must be between 1 and " + MaxAroundPlayerValue + ".");
                return;
            }

            CastleMinerZGame game = CastleMinerZGame.Instance;
            BlockTerrain terrain = BlockTerrain.Instance;
            if (!ValidateReady(game, terrain))
                return;

            string savePath = GetCurrentWorldSavePath(game);
            string outputFolder = CreateExportFolder(game, "AroundPlayer_" + value.ToString());
            if (!string.IsNullOrEmpty(savePath))
                TryCopyWorldInfo(savePath, outputFolder);

            List<IntVector3> targets = ChunkTargetReader.ReadSquareAroundPlayerTargets(game.LocalPlayer.LocalPosition, value);
            HashSet<string> sourceSnapshot = ReadSourceChunkSnapshot(savePath);

            _job = new HydrationJob(game, targets, outputFolder, restoreOriginalPositionAfterFinish: true, sourceWorldFolder: savePath, originalSourceChunkFiles: sourceSnapshot);
            _job.Start("around-player", "value " + value + " = " + targets.Count + " target chunk(s)");
        }

        /// <summary>
        /// Immediately exports chunks that are already loaded in the current terrain window.
        /// </summary>
        private static void ExportCurrentLoadedWindow()
        {
            CastleMinerZGame game = CastleMinerZGame.Instance;
            BlockTerrain terrain = BlockTerrain.Instance;
            if (!ValidateReady(game, terrain))
                return;

            string savePath = GetCurrentWorldSavePath(game);
            string outputFolder = CreateExportFolder(game, "LoadedWindow");
            if (!string.IsNullOrEmpty(savePath))
                TryCopyWorldInfo(savePath, outputFolder);

            List<IntVector3> chunks = ChunkTargetReader.ReadLoadedWindowTargets(terrain);
            int written = 0;
            int skipped = 0;

            foreach (IntVector3 chunk in chunks)
            {
                if (ChunkExporter.ExportChunk(terrain, chunk, outputFolder, skipAirBlocks: true))
                    written++;
                else
                    skipped++;
            }

            ExportSummary.Write(outputFolder, chunks.Count, written, skipped, "loaded-window", game.CurrentWorld);
            SendFeedback("Exported loaded window: " + written + " chunk(s). Output: " + outputFolder);
        }
        #endregion

        #region Game/world validation and export paths

        /// <summary>
        /// Verifies that the game, world, local player, and terrain are ready for exporting.
        /// </summary>
        private static bool ValidateReady(CastleMinerZGame game, BlockTerrain terrain)
        {
            if (game == null || game.CurrentWorld == null || game.GameScreen == null)
            {
                SendFeedback("Load or join a world first.");
                return false;
            }

            if (game.LocalPlayer == null)
            {
                SendFeedback("Local player is not ready yet.");
                return false;
            }

            if (terrain == null || !terrain.IsReady)
            {
                SendFeedback("Terrain is not ready yet. Wait for the world to finish loading.");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Resolves the active CMZ world save folder from ChunkCache first, then WorldInfo.SavePath.
        /// </summary>
        private static string GetCurrentWorldSavePath(CastleMinerZGame game)
        {
            try
            {
                if (ChunkCache.Instance != null && !string.IsNullOrEmpty(ChunkCache.Instance.RootPath))
                    return ChunkCache.Instance.RootPath;
            }
            catch { }

            try
            {
                if (game != null && game.CurrentWorld != null && !string.IsNullOrEmpty(game.CurrentWorld.SavePath))
                    return game.CurrentWorld.SavePath;
            }
            catch { }

            return null;
        }

        /// <summary>
        /// Creates a timestamped export folder under !Mods/CMZFullChunkExporter/Exports.
        /// </summary>
        private static string CreateExportFolder(CastleMinerZGame game, string modeName)
        {
            string worldName = "World";
            try
            {
                if (game != null && game.CurrentWorld != null && !string.IsNullOrEmpty(game.CurrentWorld.Name))
                    worldName = game.CurrentWorld.Name;
            }
            catch { }

            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "!Mods", "CMZFullChunkExporter", "Exports");
            string folderName = SanitizeFileName(worldName) + "_" + modeName + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string output = Path.Combine(root, folderName);
            Directory.CreateDirectory(output);
            return output;
        }

        /// <summary>
        /// Copies world.info into the export folder so downstream tools can inspect world metadata.
        /// </summary>
        private static void TryCopyWorldInfo(string sourceWorldFolder, string outputFolder)
        {
            try
            {
                string source = Path.Combine(sourceWorldFolder, "world.info");
                if (File.Exists(source))
                    File.Copy(source, Path.Combine(outputFolder, "world.info"), true);
            }
            catch (Exception ex)
            {
                Log("Could not copy world.info: " + ex.Message);
            }
        }

        /// <summary>
        /// Captures the original source chunk file names before teleporting begins.
        /// </summary>
        private static HashSet<string> ReadSourceChunkSnapshot(string worldFolder)
        {
            HashSet<string> snapshot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (string.IsNullOrEmpty(worldFolder) || !Directory.Exists(worldFolder))
                    return snapshot;

                string[] files = Directory.GetFiles(worldFolder, "X*Y-64Z*.dat", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                    snapshot.Add(Path.GetFileName(files[i]));
            }
            catch (Exception ex)
            {
                Log("Could not snapshot source chunk files: " + ex.Message);
            }

            return snapshot;
        }

        /// <summary>
        /// Replaces invalid file-name characters so world names are safe to use in export folders.
        /// </summary>
        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "World";

            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');

            name = name.Trim();
            return name.Length == 0 ? "World" : name;
        }
        #endregion

        #region Hydration/export job

        /// <summary>
        /// Teleports through target chunks, waits for terrain to load, exports full block data,
        /// restores the player position, and cleans up newly-created source chunk files.
        /// </summary>
        private sealed class HydrationJob
        {
            private const float MinimumWaitAfterTeleportSeconds = 2.0f;
            private const float StatusIntervalSeconds           = 5.0f;
            private const int   MaxNoProgressTeleports          = 3;

            private readonly CastleMinerZGame _game;
            private readonly List<IntVector3> _targets;
            private readonly HashSet<string>  _pending;
            private readonly string           _outputFolder;
            private readonly string           _sourceWorldFolder;
            private readonly HashSet<string>  _originalSourceChunkFiles;
            private readonly bool             _restoreOriginalPositionAfterFinish;
            private readonly Vector3          _originalPosition;

            private bool       _started;
            private bool       _finished;
            private bool       _waitingForTerrain;
            private float      _waitSeconds;
            private float      _statusSeconds;
            private int        _written;
            private int        _skipped;
            private int        _teleports;
            private int        _noProgressTeleports;
            private IntVector3 _currentTarget;

            /// <summary>True when this job has completed or was cancelled.</summary>
            public bool IsFinished { get { return _finished; } }

            /// <summary>
            /// Creates a job without source-world cleanup.
            /// </summary>
            public HydrationJob(CastleMinerZGame game, List<IntVector3> targets, string outputFolder, bool restoreOriginalPositionAfterFinish)
                : this(game, targets, outputFolder, restoreOriginalPositionAfterFinish, null, null)
            {
            }

            /// <summary>
            /// Creates a job with optional source-world cleanup using an original chunk-file snapshot.
            /// </summary>
            public HydrationJob(CastleMinerZGame game, List<IntVector3> targets, string outputFolder, bool restoreOriginalPositionAfterFinish, string sourceWorldFolder, HashSet<string> originalSourceChunkFiles)
            {
                _game = game;
                _targets = targets;
                _outputFolder = outputFolder;
                _sourceWorldFolder = sourceWorldFolder;
                _originalSourceChunkFiles = originalSourceChunkFiles;
                _restoreOriginalPositionAfterFinish = restoreOriginalPositionAfterFinish;
                _originalPosition = game.LocalPlayer.LocalPosition;

                _pending = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < targets.Count; i++)
                    _pending.Add(ChunkKey(targets[i]));
            }

            /// <summary>
            /// Marks the job started and prints the initial export notice.
            /// </summary>
            public void Start(string mode, string detail)
            {
                _started = true;
                SendFeedback("Starting " + mode + " export: " + detail + ".");
                SendFeedback("This may teleport through the world to let CMZ generate terrain.");
                if (!string.IsNullOrEmpty(_sourceWorldFolder) && _originalSourceChunkFiles != null)
                    SendFeedback("Source chunk list is snapshotted; newly-created source chunks will be cleaned up after export.");
                SendFeedback("Output: " + _outputFolder);
            }

            /// <summary>
            /// Runs one state-machine step: teleport, wait for terrain, export loaded pending chunks, or finish.
            /// </summary>
            public void Tick(GameTime gameTime)
            {
                if (!_started || _finished)
                    return;

                if (_game == null || _game.CurrentWorld == null || _game.GameScreen == null || _game.LocalPlayer == null)
                {
                    Finish("game/world/player became unavailable", restoreOriginalPosition: false);
                    return;
                }

                BlockTerrain terrain = BlockTerrain.Instance;
                if (terrain == null)
                    return;

                float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
                _statusSeconds += dt;

                if (_pending.Count == 0)
                {
                    Finish("complete", _restoreOriginalPositionAfterFinish);
                    return;
                }

                if (_waitingForTerrain)
                {
                    _waitSeconds += dt;

                    bool ready = terrain.IsReady && terrain.MinimallyLoaded && _waitSeconds >= MinimumWaitAfterTeleportSeconds;
                    if (ready)
                    {
                        int before = _pending.Count;
                        ExportLoadedPendingChunks(terrain);
                        int exported = before - _pending.Count;

                        _waitingForTerrain = false;
                        _waitSeconds = 0f;

                        if (exported == 0)
                        {
                            _noProgressTeleports++;
                            if (_noProgressTeleports >= MaxNoProgressTeleports)
                            {
                                Finish("stopped after repeated teleports with no loaded target chunks", restoreOriginalPosition: true);
                                return;
                            }
                        }
                        else
                        {
                            _noProgressTeleports = 0;
                        }
                    }
                }
                else
                {
                    if (!TryGetNextPendingTarget(out IntVector3 next))
                    {
                        Finish("complete", _restoreOriginalPositionAfterFinish);
                        return;
                    }

                    _currentTarget = next;
                    TeleportNearChunk(next);
                    _waitingForTerrain = true;
                    _waitSeconds = 0f;
                    _teleports++;
                }

                if (_statusSeconds >= StatusIntervalSeconds)
                {
                    _statusSeconds = 0f;
                    SendFeedback(GetStatusLine());
                }
            }

            /// <summary>
            /// Cancels the job, optionally restores the player position, and cleans generated source chunks.
            /// </summary>
            public void Cancel(bool restoreOriginalPosition)
            {
                if (restoreOriginalPosition)
                    RestoreOriginalPosition();
                CleanupGeneratedSourceChunks();
                _finished = true;
            }

            /// <summary>
            /// Builds the current progress line used by /exportchunks status.
            /// </summary>
            public string GetStatusLine()
            {
                int done = _targets.Count - _pending.Count;
                return "" + done + "/" + _targets.Count + " target chunk(s), written " + _written + ", skipped " + _skipped + ", teleports " + _teleports + ".";
            }

            /// <summary>
            /// Finds the next target that has not been exported yet.
            /// </summary>
            private bool TryGetNextPendingTarget(out IntVector3 target)
            {
                for (int i = 0; i < _targets.Count; i++)
                {
                    if (_pending.Contains(ChunkKey(_targets[i])))
                    {
                        target = _targets[i];
                        return true;
                    }
                }

                target = default;
                return false;
            }

            /// <summary>
            /// Moves the player near the center of the target chunk so CMZ loads/generates it.
            /// </summary>
            private void TeleportNearChunk(IntVector3 chunkCorner)
            {
                // Center the terrain window near the requested chunk, high enough to avoid burying the player.
                Vector3 destination = new Vector3(chunkCorner.X + 8f, 96f, chunkCorner.Z + 8f);
                _game.GameScreen.TeleportToLocation(destination, false);
            }

            /// <summary>
            /// Exports pending target chunks that are currently loaded in the terrain window.
            /// </summary>
            private void ExportLoadedPendingChunks(BlockTerrain terrain)
            {
                List<IntVector3> toExport = new List<IntVector3>();

                foreach (IntVector3 chunk in _targets)
                {
                    string key = ChunkKey(chunk);
                    if (!_pending.Contains(key))
                        continue;

                    if (ChunkExporter.IsChunkLoaded(terrain, chunk))
                        toExport.Add(chunk);
                }

                for (int i = 0; i < toExport.Count; i++)
                {
                    IntVector3 chunk = toExport[i];
                    string key = ChunkKey(chunk);

                    if (ChunkExporter.ExportChunk(terrain, chunk, _outputFolder, skipAirBlocks: true))
                        _written++;
                    else
                        _skipped++;

                    _pending.Remove(key);
                }
            }

            /// <summary>
            /// Completes the job, writes the summary, restores position if requested, and cleans source chunks.
            /// </summary>
            private void Finish(string reason, bool restoreOriginalPosition)
            {
                if (restoreOriginalPosition)
                    RestoreOriginalPosition();

                CleanupGeneratedSourceChunks();

                ExportSummary.Write(_outputFolder, _targets.Count, _written, _skipped, reason, _game.CurrentWorld);
                SendFeedback("Finished: " + reason + ". Written " + _written + "/" + _targets.Count + " chunk(s). Output: " + _outputFolder);
                _finished = true;
            }

            /// <summary>
            /// Removes source .dat files that were created during the export but were not in the original snapshot.
            /// </summary>
            private void CleanupGeneratedSourceChunks()
            {
                try
                {
                    if (string.IsNullOrEmpty(_sourceWorldFolder) || _originalSourceChunkFiles == null || !Directory.Exists(_sourceWorldFolder))
                        return;

                    int removed = 0;
                    string[] files = Directory.GetFiles(_sourceWorldFolder, "X*Y-64Z*.dat", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < files.Length; i++)
                    {
                        string name = Path.GetFileName(files[i]);
                        if (_originalSourceChunkFiles.Contains(name))
                            continue;

                        File.Delete(files[i]);
                        removed++;
                    }

                    if (removed > 0)
                        SendFeedback("Removed " + removed + " newly-created source chunk file(s) to avoid expanding the source world.");
                }
                catch (Exception ex)
                {
                    Log("Could not clean up newly-created source chunk files: " + ex.Message);
                }
            }

            /// <summary>
            /// Attempts to return the local player to the position captured when the job started.
            /// </summary>
            private void RestoreOriginalPosition()
            {
                try
                {
                    if (_game != null && _game.GameScreen != null)
                        _game.GameScreen.TeleportToLocation(_originalPosition, false);
                }
                catch (Exception ex)
                {
                    Log("Could not restore original position: " + ex.Message);
                }
            }
        }
        #endregion

        #region Chunk target discovery

        /// <summary>
        /// Builds chunk target lists from source chunk filenames, the player position, or the loaded terrain window.
        /// </summary>
        private static class ChunkTargetReader
        {
            /// <summary>
            /// Reads existing CMZ chunk filenames from a world folder and converts them into chunk-corner targets.
            /// </summary>
            public static List<IntVector3> ReadTargetsFromWorldFolder(string worldFolder)
            {
                List<IntVector3> targets = new List<IntVector3>();
                HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

                string[] files = Directory.GetFiles(worldFolder, "X*Y-64Z*.dat", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    if (!TryParseChunkFile(files[i], out IntVector3 chunk))
                        continue;

                    string key = ChunkKey(chunk);
                    if (seen.Add(key))
                        targets.Add(chunk);
                }

                targets.Sort(CompareChunkCorners);
                return targets;
            }

            /// <summary>
            /// Builds a square target list centered on the player's current chunk.
            /// </summary>
            public static List<IntVector3> ReadSquareAroundPlayerTargets(Vector3 playerPosition, int value)
            {
                // User-facing value is count-like: 1 = current chunk only, 2 = current chunk + one ring.
                int ringRadius = Math.Max(0, value - 1);
                int centerX = FloorToChunk((int)Math.Floor(playerPosition.X));
                int centerZ = FloorToChunk((int)Math.Floor(playerPosition.Z));

                List<IntVector3> targets = new List<IntVector3>();
                for (int dz = -ringRadius; dz <= ringRadius; dz++)
                {
                    for (int dx = -ringRadius; dx <= ringRadius; dx++)
                    {
                        targets.Add(new IntVector3(centerX + dx * 16, -64, centerZ + dz * 16));
                    }
                }

                targets.Sort(CompareChunkCorners);
                return targets;
            }

            /// <summary>
            /// Builds a target list from the currently loaded 24x24 terrain window.
            /// </summary>
            public static List<IntVector3> ReadLoadedWindowTargets(BlockTerrain terrain)
            {
                List<IntVector3> targets = new List<IntVector3>();

                Vector3 minPos = terrain.MakePositionFromIndexVector(IntVector3.Zero);
                int minX = FloorToChunk((int)Math.Floor(minPos.X));
                int minZ = FloorToChunk((int)Math.Floor(minPos.Z));

                for (int z = 0; z < 24; z++)
                {
                    for (int x = 0; x < 24; x++)
                    {
                        IntVector3 chunk = new IntVector3(minX + x * 16, -64, minZ + z * 16);
                        if (ChunkExporter.IsChunkLoaded(terrain, chunk))
                            targets.Add(chunk);
                    }
                }

                return targets;
            }

            /// <summary>
            /// Parses CMZ chunk filenames like X0Y-64Z16.dat into normalized 16-block chunk corners.
            /// </summary>
            private static bool TryParseChunkFile(string path, out IntVector3 chunk)
            {
                chunk = default;
                string name = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrEmpty(name) || name[0] != 'X')
                    return false;

                int yIndex = name.IndexOf('Y');
                int zIndex = name.IndexOf('Z', yIndex + 1);
                if (yIndex <= 1 || zIndex <= yIndex + 1)
                    return false;

                if (!int.TryParse(name.Substring(1, yIndex - 1), out int x))
                    return false;
                if (!int.TryParse(name.Substring(yIndex + 1, zIndex - yIndex - 1), out _))
                    return false;
                if (!int.TryParse(name.Substring(zIndex + 1), out int z))
                    return false;

                chunk = new IntVector3(FloorToChunk(x), -64, FloorToChunk(z));
                return true;
            }

            /// <summary>
            /// Sorts chunks by Z first, then X, so export traversal is stable and predictable.
            /// </summary>
            private static int CompareChunkCorners(IntVector3 a, IntVector3 b)
            {
                int az = a.Z.CompareTo(b.Z);
                if (az != 0)
                    return az;
                return a.X.CompareTo(b.X);
            }
        }
        #endregion

        #region Raw CMZ chunk export

        /// <summary>
        /// Reads loaded terrain through CMZ APIs and writes raw, unwrapped CMZ-style chunk payloads.
        /// </summary>
        private static class ChunkExporter
        {
            /// <summary>
            /// Returns true when the target chunk center is inside the world and its terrain region is loaded.
            /// </summary>
            public static bool IsChunkLoaded(BlockTerrain terrain, IntVector3 chunkCorner)
            {
                if (terrain == null || !terrain.IsReady)
                    return false;

                Vector3 center = new Vector3(chunkCorner.X + 8f, 0f, chunkCorner.Z + 8f);
                if (!terrain.IsInsideWorld(center))
                    return false;

                try
                {
                    return terrain.RegionIsLoaded(center);
                }
                catch
                {
                    return false;
                }
            }

            /// <summary>
            /// Exports one full 16 x 128 x 16 chunk as a raw CMZ delta-style payload.
            /// </summary>
            /// <remarks>
            /// The output format intentionally matches CMZToMCWorldConverter's raw input reader:
            /// uint magic, int count, then packed int entries.
            /// </remarks>
            public static bool ExportChunk(BlockTerrain terrain, IntVector3 chunkCorner, string outputFolder, bool skipAirBlocks)
            {
                if (!IsChunkLoaded(terrain, chunkCorner))
                    return false;

                List<int> entries = new List<int>(32768);

                for (int z = 0; z < 16; z++)
                {
                    for (int x = 0; x < 16; x++)
                    {
                        for (int localY = 0; localY < 128; localY++)
                        {
                            int worldY = localY - 64;
                            IntVector3 world = new IntVector3(chunkCorner.X + x, worldY, chunkCorner.Z + z);
                            BlockTypeEnum type = terrain.GetBlockWithChanges(world);

                            if (skipAirBlocks && (type == BlockTypeEnum.Empty || type == BlockTypeEnum.NumberOfBlocks))
                                continue;

                            int entry = CreateDeltaEntry(x, localY, z, type);
                            entries.Add(entry);
                        }
                    }
                }

                Directory.CreateDirectory(outputFolder);
                string file = Path.Combine(outputFolder, MakeChunkFileName(chunkCorner));

                using (FileStream fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.Read))
                using (BinaryWriter writer = new BinaryWriter(fs))
                {
                    writer.Write(3203334144U);
                    writer.Write(entries.Count);
                    for (int i = 0; i < entries.Count; i++)
                        writer.Write(entries[i]);
                }

                return true;
            }

            /// <summary>
            /// Packs block id and local coordinates into the same 32-bit entry layout used by CMZ chunk deltas.
            /// </summary>
            private static int CreateDeltaEntry(int localX, int localY, int localZ, BlockTypeEnum type)
            {
                return (((int)type & 255) << 24) |
                       ((localX & 15) << 16) |
                       ((localY & 127) << 8) |
                       (localZ & 15);
            }
        }
        #endregion

        #region Export summary file

        /// <summary>
        /// Writes a small text summary next to the exported chunk files for troubleshooting and downstream use.
        /// </summary>
        private static class ExportSummary
        {
            /// <summary>
            /// Creates hydrated-chunks-summary.txt in the export output folder.
            /// </summary>
            public static void Write(string outputFolder, int targetCount, int written, int skipped, string reason, WorldInfo world)
            {
                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("CMZ Full Chunk Export Summary");
                    sb.AppendLine("=============================");
                    sb.AppendLine("Reason:     " + reason);
                    sb.AppendLine("Targets:    " + targetCount);
                    sb.AppendLine("Written:    " + written);
                    sb.AppendLine("Skipped:    " + skipped);
                    sb.AppendLine("CreatedUtc: " + DateTime.UtcNow.ToString("o"));

                    if (world != null)
                    {
                        sb.AppendLine("WorldName:  " + world.Name);
                        sb.AppendLine("WorldID:    " + world.WorldID);
                        sb.AppendLine("Seed:       " + world.Seed);
                        sb.AppendLine("SavePath:   " + world.SavePath);
                    }

                    sb.AppendLine();
                    sb.AppendLine("These .dat files are raw, unwrapped CMZ-style chunk payloads:");
                    sb.AppendLine("  uint magic = 3203334144");
                    sb.AppendLine("  int count");
                    sb.AppendLine("  int packedEntry[count]");
                    sb.AppendLine();
                    sb.AppendLine("Use this folder as CMZToMCWorldConverter InputCmzWorldFolder with AllowRawChunkFiles=true.");

                    File.WriteAllText(Path.Combine(outputFolder, "hydrated-chunks-summary.txt"), sb.ToString());
                }
                catch (Exception ex)
                {
                    Log("Could not write summary: " + ex.Message);
                }
            }
        }
        #endregion

        #region Shared chunk helpers

        /// <summary>
        /// Creates a dictionary/set key for a chunk based on horizontal chunk corner.
        /// </summary>
        private static string ChunkKey(IntVector3 chunk)
        {
            return chunk.X.ToString() + "," + chunk.Z.ToString();
        }

        /// <summary>
        /// Builds the CMZ-style chunk filename for a chunk-corner coordinate.
        /// </summary>
        private static string MakeChunkFileName(IntVector3 chunk)
        {
            return "X" + chunk.X + "Y-64Z" + chunk.Z + ".dat";
        }

        /// <summary>
        /// Floors an arbitrary block coordinate to its 16-block chunk-corner coordinate.
        /// </summary>
        private static int FloorToChunk(int value)
        {
            return (int)(Math.Floor(value / 16.0) * 16.0);
        }
        #endregion
    }
}
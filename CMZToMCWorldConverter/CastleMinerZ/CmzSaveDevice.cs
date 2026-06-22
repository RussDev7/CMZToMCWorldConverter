/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using CMZToMCWorldConverter.Configuration;
using System.Security.Cryptography;
using System.IO.Compression;
using System.Text;
using System.IO;
using System;

namespace CMZToMCWorldConverter.CastleMinerZ
{
    /// <summary>
    /// Reads CastleMiner Z / DNA SaveDevice RTSD-wrapped files.
    /// </summary>
    /// <remarks>
    /// Stock Steam CMZ chunk .dat files are usually loaded through SaveDevice.Load(...), which means
    /// they are RTSD wrapped, optionally compressed, encrypted, and MD5 checked.
    /// </remarks>
    public static class CmzSaveDevice
    {
        #region Constants

        private const int SaveDeviceFileIdent = 1146311762;
        private const int SaveDeviceFileVersion = 5;
        private const uint SaveDeviceCompressed = 1U;
        private const uint SaveDeviceEncrypted = 2U;

        private static readonly byte[] SaveDeviceCommonKey = new byte[]
        {
            236, 34, 252, 119, 2, 225, 246, 242, 214, 172,
            157, 191, 175, 246, 57, 246
        };
        #endregion

        #region Key Resolution

        /// <summary>
        /// Resolves the SaveDevice key used to unwrap CMZ chunk files.
        /// </summary>
        public static byte[] ResolveSaveDeviceKey(string cmzWorldFolder, CastleMinerZConfig config, out string description)
        {
            if (config.UseCommonSaveDeviceKey)
            {
                description = "CommonKey fallback (non-Steam/legacy only)";
                return SaveDeviceCommonKey;
            }

            if (!string.IsNullOrWhiteSpace(config.SaveDeviceSteamId))
            {
                string steamId = config.SaveDeviceSteamId.Trim();
                description = "explicit SteamID " + steamId + " from config";
                return MakeSteamSaveKey(steamId);
            }

            if (config.InferSaveDeviceSteamIdFromInputPath)
            {
                string steamId = InferSteamIdFromCmzWorldFolder(cmzWorldFolder);
                if (!string.IsNullOrEmpty(steamId))
                {
                    description = "inferred SteamID " + steamId + " from CMZ world path";
                    return MakeSteamSaveKey(steamId);
                }
            }

            throw new InvalidOperationException(
                "Could not determine CMZ SaveDevice key. Steam CastleMiner Z saves use MD5(SteamID + \"CMZ778\"). " +
                "Your input folder should usually look like: C:/Users/<you>/AppData/Local/CastleMinerZ/<SteamID>/Worlds/<WorldGuid>. " +
                "Or set CastleMinerZ.SaveDeviceSteamId explicitly to the numeric SteamID folder name. " +
                "Only set CastleMinerZ.UseCommonSaveDeviceKey=true for old/non-Steam saves.");
        }

        private static string InferSteamIdFromCmzWorldFolder(string cmzWorldFolder)
        {
            if (string.IsNullOrWhiteSpace(cmzWorldFolder))
                return null;

            DirectoryInfo world = new DirectoryInfo(Path.GetFullPath(cmzWorldFolder));
            DirectoryInfo worlds = world.Parent;
            DirectoryInfo saveRoot = worlds?.Parent;
            if (saveRoot == null)
                return null;

            string candidate = saveRoot.Name;
            if (ulong.TryParse(candidate, out _))
                return candidate;

            return null;
        }

        private static byte[] MakeSteamSaveKey(string steamId)
        {
            using (MD5 md5 = MD5.Create())
                return md5.ComputeHash(Encoding.UTF8.GetBytes(steamId + "CMZ778"));
        }
        #endregion

        #region Loading / Unwrapping

        /// <summary>
        /// Loads a CMZ file and unwraps it if it begins with the RTSD SaveDevice header.
        /// </summary>
        public static byte[] LoadPossiblyWrappedFile(string path, byte[] saveDeviceKey, bool allowRaw)
        {
            byte[] file = File.ReadAllBytes(path);
            if (file.Length < 4)
                return file;

            using (MemoryStream ms = new MemoryStream(file))
            using (BinaryReader reader = new BinaryReader(ms))
            {
                int ident = reader.ReadInt32();
                if (ident != SaveDeviceFileIdent)
                {
                    if (allowRaw)
                        return file;

                    throw new InvalidDataException("CMZ file is not RTSD SaveDevice wrapped: " + path);
                }

                int version = reader.ReadInt32();
                if (version < 3 || version > SaveDeviceFileVersion)
                    throw new InvalidDataException("Unsupported SaveDevice file version: " + version);

                uint options = reader.ReadUInt32();
                int dataLength = reader.ReadInt32();
                byte[] data = reader.ReadBytes(dataLength);
                if (data.Length != dataLength)
                    throw new EndOfStreamException("Truncated SaveDevice file payload.");

                if ((options & SaveDeviceEncrypted) != 0)
                {
                    data = ReadTamperProofPayload(data, saveDeviceKey);
                }

                if ((options & SaveDeviceCompressed) != 0)
                    data = DecompressLikeSaveDevice(data);

                return data;
            }
        }

        private static byte[] ReadTamperProofPayload(byte[] data, byte[] saveDeviceKey)
        {
            if (saveDeviceKey == null || saveDeviceKey.Length == 0)
                throw new InvalidOperationException("Cannot decrypt CMZ SaveDevice file because the SaveDevice key was not resolved.");

            using (MemoryStream ms = new MemoryStream(data))
            using (BinaryReader reader = new BinaryReader(ms))
            {
                int hashLength = reader.ReadInt32();
                byte[] expectedHash = reader.ReadBytes(hashLength);
                int encryptedLength = reader.ReadInt32();
                byte[] encrypted = reader.ReadBytes(encryptedLength);
                if (encrypted.Length != encryptedLength)
                    throw new EndOfStreamException("Truncated encrypted SaveDevice payload.");

                byte[] actualHash;
                using (MD5 md5 = MD5.Create())
                    actualHash = md5.ComputeHash(encrypted);

                if (!BytesEqual(expectedHash, actualHash))
                    throw new InvalidDataException("SaveDevice MD5 check failed. The SteamID/key may be wrong.");

                return DecryptLikeSaveDevice(saveDeviceKey, encrypted);
            }
        }
        #endregion

        #region Compression / Encryption

        private static byte[] DecompressLikeSaveDevice(byte[] data)
        {
            using (MemoryStream inMs = new MemoryStream(data))
            using (DeflateStream ds = new DeflateStream(inMs, CompressionMode.Decompress, true))
            using (BinaryReader br = new BinaryReader(ds))
            {
                int len = br.ReadInt32();
                if (len < 0)
                    throw new InvalidDataException("Negative decompressed payload length.");
                byte[] payload = br.ReadBytes(len);
                if (payload.Length != len)
                    throw new EndOfStreamException("Truncated decompressed payload.");
                return payload;
            }
        }

        private static byte[] DecryptLikeSaveDevice(byte[] key, byte[] cipher)
        {
            byte[] plain = AesEcbNoPadding(key, cipher, false);
            using (MemoryStream ms = new MemoryStream(plain))
            using (BinaryReader br = new BinaryReader(ms))
            {
                int len = br.ReadInt32();
                if (len < 0 || len > plain.Length - 4)
                    throw new InvalidDataException("Invalid encrypted payload length.");
                return br.ReadBytes(len);
            }
        }

        private static byte[] AesEcbNoPadding(byte[] key, byte[] input, bool encrypt)
        {
            using (Aes aes = Aes.Create())
            {
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.None;
                aes.Key = key;
                aes.IV = new byte[aes.BlockSize / 8];
                using (ICryptoTransform xform = encrypt ? aes.CreateEncryptor() : aes.CreateDecryptor())
                    return xform.TransformFinalBlock(input, 0, input.Length);
            }
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;

            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];

            return diff == 0;
        }
        #endregion
    }
}
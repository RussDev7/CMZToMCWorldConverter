/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using System.Text;
using System.IO;
using System;

namespace CMZToMCWorldConverter.Minecraft
{
    /// <summary>
    /// Minimal big-endian writer used for Minecraft NBT and Anvil region headers.
    /// </summary>
    internal sealed class BigEndianBinaryWriter : IDisposable
    {
        private readonly BinaryWriter _writer;

        public BigEndianBinaryWriter(Stream stream)
        {
            _writer = new BinaryWriter(stream, Encoding.UTF8, true);
        }

        public void WriteByte(byte value)
        {
            _writer.Write(value);
        }

        public void WriteBytes(byte[] value)
        {
            _writer.Write(value);
        }

        public void WriteInt16(short value)
        {
            _writer.Write(new[]
            {
                (byte)((value >> 8) & 255),
                (byte)(value & 255)
            });
        }

        public void WriteInt32(int value)
        {
            _writer.Write(new[]
            {
                (byte)((value >> 24) & 255),
                (byte)((value >> 16) & 255),
                (byte)((value >> 8) & 255),
                (byte)(value & 255)
            });
        }

        public void WriteInt64(long value)
        {
            _writer.Write(new[]
            {
                (byte)((value >> 56) & 255),
                (byte)((value >> 48) & 255),
                (byte)((value >> 40) & 255),
                (byte)((value >> 32) & 255),
                (byte)((value >> 24) & 255),
                (byte)((value >> 16) & 255),
                (byte)((value >> 8) & 255),
                (byte)(value & 255)
            });
        }

        public void WriteSingle(float value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            if (BitConverter.IsLittleEndian)
                Array.Reverse(bytes);
            _writer.Write(bytes);
        }

        public void WriteDouble(double value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            if (BitConverter.IsLittleEndian)
                Array.Reverse(bytes);
            _writer.Write(bytes);
        }

        public void WriteString(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            if (bytes.Length > ushort.MaxValue)
                throw new InvalidDataException("NBT string is too long.");

            WriteInt16((short)bytes.Length);
            WriteBytes(bytes);
        }

        public void Dispose()
        {
            _writer.Dispose();
        }
    }
}
/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

using System.Collections.Generic;
using System.IO.Compression;
using System.IO;
using System;

namespace CMZToMCWorldConverter.Minecraft
{
    /// <summary>
    /// Tiny NBT writer for the subset of Minecraft Java NBT needed by this converter.
    /// </summary>
    internal static class Nbt
    {
        #region Tag IDs

        public const byte End = 0;
        public const byte Byte = 1;
        public const byte Short = 2;
        public const byte Int = 3;
        public const byte Long = 4;
        public const byte Float = 5;
        public const byte Double = 6;
        public const byte String = 8;
        public const byte List = 9;
        public const byte Compound = 10;
        public const byte IntArray = 11;
        public const byte LongArray = 12;

        #endregion

        #region Root Writing

        public static byte[] WriteUncompressed(string rootName, NbtCompoundTag root)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                WriteToStream(ms, rootName, root);
                return ms.ToArray();
            }
        }

        public static byte[] WriteGZip(string rootName, NbtCompoundTag root)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (GZipStream gzip = new GZipStream(ms, CompressionMode.Compress, true))
                {
                    WriteToStream(gzip, rootName, root);
                }
                return ms.ToArray();
            }
        }

        private static void WriteToStream(Stream stream, string rootName, NbtCompoundTag root)
        {
            using (BigEndianBinaryWriter writer = new BigEndianBinaryWriter(stream))
            {
                writer.WriteByte(Compound);
                writer.WriteString(rootName ?? string.Empty);
                root.WritePayload(writer);
            }
        }
        #endregion
    }

    internal abstract class NbtTag
    {
        public abstract byte TagId { get; }
        public abstract void WritePayload(BigEndianBinaryWriter writer);
    }

    internal sealed class NbtByteTag : NbtTag
    {
        private readonly byte _value;
        public NbtByteTag(byte value) { _value = value; }
        public override byte TagId { get { return Nbt.Byte; } }
        public override void WritePayload(BigEndianBinaryWriter writer) { writer.WriteByte(_value); }
    }

    internal sealed class NbtIntTag : NbtTag
    {
        private readonly int _value;
        public NbtIntTag(int value) { _value = value; }
        public override byte TagId { get { return Nbt.Int; } }
        public override void WritePayload(BigEndianBinaryWriter writer) { writer.WriteInt32(_value); }
    }

    internal sealed class NbtLongTag : NbtTag
    {
        private readonly long _value;
        public NbtLongTag(long value) { _value = value; }
        public override byte TagId { get { return Nbt.Long; } }
        public override void WritePayload(BigEndianBinaryWriter writer) { writer.WriteInt64(_value); }
    }

    internal sealed class NbtFloatTag : NbtTag
    {
        private readonly float _value;
        public NbtFloatTag(float value) { _value = value; }
        public override byte TagId { get { return Nbt.Float; } }
        public override void WritePayload(BigEndianBinaryWriter writer) { writer.WriteSingle(_value); }
    }

    internal sealed class NbtDoubleTag : NbtTag
    {
        private readonly double _value;
        public NbtDoubleTag(double value) { _value = value; }
        public override byte TagId { get { return Nbt.Double; } }
        public override void WritePayload(BigEndianBinaryWriter writer) { writer.WriteDouble(_value); }
    }

    internal sealed class NbtStringTag : NbtTag
    {
        private readonly string _value;
        public NbtStringTag(string value) { _value = value ?? string.Empty; }
        public override byte TagId { get { return Nbt.String; } }
        public override void WritePayload(BigEndianBinaryWriter writer) { writer.WriteString(_value); }
    }

    internal sealed class NbtIntArrayTag : NbtTag
    {
        private readonly int[] _values;
        public NbtIntArrayTag(int[] values) { _values = values ?? new int[0]; }
        public override byte TagId { get { return Nbt.IntArray; } }
        public override void WritePayload(BigEndianBinaryWriter writer)
        {
            writer.WriteInt32(_values.Length);
            for (int i = 0; i < _values.Length; i++)
                writer.WriteInt32(_values[i]);
        }
    }

    internal sealed class NbtLongArrayTag : NbtTag
    {
        private readonly long[] _values;
        public NbtLongArrayTag(long[] values) { _values = values ?? new long[0]; }
        public override byte TagId { get { return Nbt.LongArray; } }
        public override void WritePayload(BigEndianBinaryWriter writer)
        {
            writer.WriteInt32(_values.Length);
            for (int i = 0; i < _values.Length; i++)
                writer.WriteInt64(_values[i]);
        }
    }

    internal sealed class NbtListTag : NbtTag
    {
        private readonly byte _elementType;
        private readonly List<NbtTag> _items = new List<NbtTag>();

        public NbtListTag(byte elementType)
        {
            _elementType = elementType;
        }

        public override byte TagId { get { return Nbt.List; } }
        public int Count { get { return _items.Count; } }

        public void Add(NbtTag item)
        {
            if (item == null)
                throw new ArgumentNullException(nameof(item));
            if (item.TagId != _elementType)
                throw new InvalidOperationException("NBT list item type does not match list element type.");

            _items.Add(item);
        }

        public override void WritePayload(BigEndianBinaryWriter writer)
        {
            writer.WriteByte(_elementType);
            writer.WriteInt32(_items.Count);
            for (int i = 0; i < _items.Count; i++)
                _items[i].WritePayload(writer);
        }
    }

    internal sealed class NbtCompoundTag : NbtTag
    {
        private readonly List<NbtNamedTag> _tags = new List<NbtNamedTag>();

        public override byte TagId { get { return Nbt.Compound; } }

        public void Add(string name, NbtTag tag)
        {
            if (tag == null)
                throw new ArgumentNullException(nameof(tag));

            _tags.Add(new NbtNamedTag(name, tag));
        }

        public void AddByte(string name, bool value) { Add(name, new NbtByteTag((byte)(value ? 1 : 0))); }
        public void AddByte(string name, byte value) { Add(name, new NbtByteTag(value)); }
        public void AddInt(string name, int value) { Add(name, new NbtIntTag(value)); }
        public void AddLong(string name, long value) { Add(name, new NbtLongTag(value)); }
        public void AddFloat(string name, float value) { Add(name, new NbtFloatTag(value)); }
        public void AddDouble(string name, double value) { Add(name, new NbtDoubleTag(value)); }
        public void AddString(string name, string value) { Add(name, new NbtStringTag(value)); }
        public void AddIntArray(string name, int[] value) { Add(name, new NbtIntArrayTag(value)); }
        public void AddLongArray(string name, long[] value) { Add(name, new NbtLongArrayTag(value)); }

        public override void WritePayload(BigEndianBinaryWriter writer)
        {
            for (int i = 0; i < _tags.Count; i++)
                _tags[i].Write(writer);

            writer.WriteByte(Nbt.End);
        }
    }

    internal sealed class NbtNamedTag
    {
        private readonly string _name;
        private readonly NbtTag _tag;

        public NbtNamedTag(string name, NbtTag tag)
        {
            _name = name ?? string.Empty;
            _tag = tag;
        }

        public void Write(BigEndianBinaryWriter writer)
        {
            writer.WriteByte(_tag.TagId);
            writer.WriteString(_name);
            _tag.WritePayload(writer);
        }
    }
}
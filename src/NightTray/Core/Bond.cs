using System.Buffers.Binary;

namespace NightTray.Core;

/// <summary>
/// Bond Compact Binary v1 type identifiers.
/// Night Light stores its settings in undocumented CloudStore values that use this format.
/// </summary>
public enum BondType : byte
{
    Stop = 0,
    StopBase = 1,
    Bool = 2,
    UInt8 = 3,
    UInt16 = 4,
    UInt32 = 5,
    UInt64 = 6,
    Float = 7,
    Double = 8,
    String = 9,
    Struct = 10,
    List = 11,
    Set = 12,
    Map = 13,
    Int8 = 14,
    Int16 = 15,
    Int32 = 16,
    Int64 = 17,
    WString = 18,
}

public sealed class BondFormatException : Exception
{
    public BondFormatException(string message)
        : base(message)
    {
    }

    public BondFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>A field that Night Light does not model, kept as its original encoded value.</summary>
public readonly record struct UnknownField(ushort Id, BondType Type, byte[] Value);

/// <summary>Collection of unmodeled Bond fields, written back in ascending field-ID order.</summary>
public sealed class UnknownFields
{
    private readonly List<UnknownField> _fields = [];

    public int Count => _fields.Count;

    public IReadOnlyList<UnknownField> Fields => _fields;

    public void Capture(CompactBinaryReader reader, ushort id, BondType type)
    {
        var raw = reader.ReadRawValue(type);
        _fields.Add(new UnknownField(id, type, raw));
    }

    internal void CaptureCopy(UnknownField field)
    {
        _fields.Add(new UnknownField(field.Id, field.Type, field.Value.ToArray()));
    }
}

internal static class BondTypeExtensions
{
    public static bool IsValueType(this BondType type) => type is >= BondType.Bool and <= BondType.WString;

    public static BondType Validate(this BondType type)
    {
        if (!type.IsValueType())
        {
            throw new BondFormatException($"invalid Bond value type {(int)type}");
        }

        return type;
    }
}

internal static class BondWidths
{
    public const int MaxNestingDepth = 64;
    public const ulong MaxContainerElements = 10_000_000;
}

public delegate void BondFieldHandler(CompactBinaryReader reader, ushort id, BondType type);

/// <summary>
/// Reader for marshaled Bond CompactBinary v1 payloads.
/// Mirrors the compact binary specification: field headers carry an absolute field ID and a
/// 5-bit type ID, integer fields use varints (signed fields use ZigZag), and structs end in 0x00.
/// </summary>
public sealed class CompactBinaryReader
{
    private readonly byte[] _data;
    private int _pos;

    public CompactBinaryReader(byte[] data)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _pos = 0;
    }

    public int Position => _pos;

    public int Remaining => _data.Length - _pos;

    public void ReadMarshaledHeader()
    {
        if (Remaining < 4 ||
            _data[_pos] != 0x43 ||
            _data[_pos + 1] != 0x42 ||
            _data[_pos + 2] != 0x01 ||
            _data[_pos + 3] != 0x00)
        {
            throw new BondFormatException("payload does not start with a Bond CompactBinary v1 header");
        }

        _pos += 4;
    }

    public void ExpectEnd()
    {
        if (_pos != _data.Length)
        {
            throw new BondFormatException($"trailing data after Bond struct at offset {_pos}");
        }
    }

    /// <summary>
    /// Reads fields until the struct terminator. The callback must consume the value of each field.
    /// Base-struct terminators are rejected here because re-encoding would flatten inheritance.
    /// </summary>
    public void ReadFields(BondFieldHandler onField)
    {
        ArgumentNullException.ThrowIfNull(onField);

        while (true)
        {
            var header = ReadFieldHeader();
            switch (header.Kind)
            {
                case FieldHeaderKind.Stop:
                    return;
                case FieldHeaderKind.StopBase:
                    throw new BondFormatException($"unexpected base-struct terminator at offset {_pos - 1}");
                case FieldHeaderKind.Field:
                    onField(this, header.Id, header.Type);
                    break;
            }
        }
    }

    public byte ReadByte()
    {
        if (_pos >= _data.Length)
        {
            throw new BondFormatException("unexpected end of Bond payload");
        }

        return _data[_pos++];
    }

    public bool ReadBool() => ReadByte() != 0;

    public sbyte ReadInt8() => unchecked((sbyte)ReadByte());

    public short ReadInt16()
    {
        ulong raw = ReadVarint();
        if (raw > ushort.MaxValue)
        {
            throw new BondFormatException("Int16 value is out of range");
        }

        uint value = (uint)raw;
        return unchecked((short)((value >> 1) ^ (uint)-(int)(value & 1)));
    }

    public int ReadInt32()
    {
        ulong raw = ReadVarint();
        if (raw > uint.MaxValue)
        {
            throw new BondFormatException("Int32 value is out of range");
        }

        uint value = (uint)raw;
        return unchecked((int)((value >> 1) ^ (uint)-(int)(value & 1)));
    }

    public ulong ReadUInt64() => ReadVarint();

    public (BondType ElementType, uint Count) ReadListHeader()
    {
        var elementType = ReadTypeByte();
        ulong count = ReadVarint();
        if (count > uint.MaxValue)
        {
            throw new BondFormatException("list count is out of range");
        }

        return (elementType, (uint)count);
    }

    public byte[] ReadBytes(int count)
    {
        if (count < 0 || count > Remaining)
        {
            throw new BondFormatException("Bond value extends past the end of the payload");
        }

        var result = new byte[count];
        Buffer.BlockCopy(_data, _pos, result, 0, count);
        _pos += count;
        return result;
    }

    /// <summary>Reads a whole field value without interpreting it, for lossless preservation.</summary>
    public byte[] ReadRawValue(BondType type)
    {
        type.Validate();
        int start = _pos;
        SkipValue(type, 0);
        var result = new byte[_pos - start];
        Buffer.BlockCopy(_data, start, result, 0, result.Length);
        return result;
    }

    private void SkipValue(BondType type, int depth)
    {
        switch (type)
        {
            case BondType.Bool:
            case BondType.UInt8:
            case BondType.Int8:
                SkipBytes(1);
                break;

            case BondType.UInt16:
            case BondType.UInt32:
            case BondType.UInt64:
            case BondType.Int16:
            case BondType.Int32:
            case BondType.Int64:
                ReadVarint();
                break;

            case BondType.Float:
                SkipBytes(4);
                break;

            case BondType.Double:
                SkipBytes(8);
                break;

            case BondType.String:
            {
                ulong length = ReadVarint();
                if (length > int.MaxValue)
                {
                    throw new BondFormatException("string length is out of range");
                }

                SkipBytes((int)length);
                break;
            }

            case BondType.WString:
            {
                ulong units = ReadVarint();
                if (units > (ulong)int.MaxValue / 2)
                {
                    throw new BondFormatException("wide string length is out of range");
                }

                SkipBytes((int)units * 2);
                break;
            }

            case BondType.Struct:
                SkipStruct(Nest(depth));
                break;

            case BondType.List:
            case BondType.Set:
            {
                int innerDepth = Nest(depth);
                var (elementType, count) = ReadListHeader();
                if (count > BondWidths.MaxContainerElements)
                {
                    throw new BondFormatException("list count is out of range");
                }

                for (uint i = 0; i < count; i++)
                {
                    SkipValue(elementType, innerDepth);
                }

                break;
            }

            case BondType.Map:
            {
                int innerDepth = Nest(depth);
                var keyType = ReadTypeByte();
                var valueType = ReadTypeByte();
                ulong count = ReadVarint();
                if (count > BondWidths.MaxContainerElements)
                {
                    throw new BondFormatException("map count is out of range");
                }

                for (ulong i = 0; i < count; i++)
                {
                    SkipValue(keyType, innerDepth);
                    SkipValue(valueType, innerDepth);
                }

                break;
            }

            default:
                throw new BondFormatException($"unsupported Bond type {(int)type}");
        }
    }

    private void SkipStruct(int depth)
    {
        while (true)
        {
            var header = ReadFieldHeader();
            switch (header.Kind)
            {
                case FieldHeaderKind.Stop:
                    return;
                case FieldHeaderKind.StopBase:
                    continue;
                case FieldHeaderKind.Field:
                    SkipValue(header.Type, depth);
                    break;
            }
        }
    }

    private void SkipBytes(int count)
    {
        if (count < 0 || count > Remaining)
        {
            throw new BondFormatException("Bond value extends past the end of the payload");
        }

        _pos += count;
    }

    private static int Nest(int depth)
    {
        if (depth >= BondWidths.MaxNestingDepth)
        {
            throw new BondFormatException("Bond nesting is too deep");
        }

        return depth + 1;
    }

    private FieldHeader ReadFieldHeader()
    {
        byte raw = ReadByte();
        int typeId = raw & 0x1F;
        int idBits = raw >> 5;

        if (typeId == 0 && idBits == 0)
        {
            return new FieldHeader(FieldHeaderKind.Stop, 0, BondType.Stop);
        }

        if (typeId == 1 && idBits == 0)
        {
            return new FieldHeader(FieldHeaderKind.StopBase, 0, BondType.StopBase);
        }

        var type = (BondType)typeId;
        if (!type.IsValueType())
        {
            throw new BondFormatException($"invalid Bond field type {(int)type}");
        }

        ushort id = idBits switch
        {
            7 => BinaryPrimitives.ReadUInt16LittleEndian(ReadBytes(2)),
            6 => ReadByte(),
            _ => (ushort)idBits,
        };

        return new FieldHeader(FieldHeaderKind.Field, id, type);
    }

    private BondType ReadTypeByte()
    {
        byte raw = ReadByte();
        var type = (BondType)(raw & 0x1F);
        return type.Validate();
    }

    private ulong ReadVarint()
    {
        ulong result = 0;

        for (int index = 0; index < 10; index++)
        {
            byte b = ReadByte();
            if (index == 9 && (b & 0xFE) != 0)
            {
                throw new BondFormatException("varint is too large");
            }

            result |= (ulong)(b & 0x7F) << (7 * index);
            if ((b & 0x80) == 0)
            {
                return result;
            }
        }

        throw new BondFormatException("varint is too long");
    }

    private enum FieldHeaderKind
    {
        Stop,
        StopBase,
        Field,
    }

    private readonly record struct FieldHeader(FieldHeaderKind Kind, ushort Id, BondType Type);
}

/// <summary>Writer for marshaled Bond CompactBinary v1 payloads.</summary>
public sealed class CompactBinaryWriter
{
    private readonly List<byte> _buffer = [];

    public static void ExpectType(ushort id, BondType found, BondType expected)
    {
        if (found != expected)
        {
            throw new BondFormatException($"field {id} has type {found}, expected {expected}");
        }
    }

    public byte[] ToArray() => _buffer.ToArray();

    public void WriteByte(byte value) => _buffer.Add(value);

    public void WriteMarshaledHeader()
    {
        WriteByte(0x43);
        WriteByte(0x42);
        WriteByte(0x01);
        WriteByte(0x00);
    }

    public void WriteBool(bool value) => WriteByte(value ? (byte)1 : (byte)0);

    public void WriteInt8(sbyte value) => WriteByte(unchecked((byte)value));

    public void WriteInt16(short value)
    {
        ushort zigzag = unchecked((ushort)((value << 1) ^ (value >> 15)));
        WriteVarint(zigzag);
    }

    public void WriteInt32(int value)
    {
        uint zigzag = unchecked((uint)((value << 1) ^ (value >> 31)));
        WriteVarint(zigzag);
    }

    public void WriteUInt64(ulong value) => WriteVarint(value);

    public void WriteListHeader(BondType elementType, uint count)
    {
        elementType.Validate();
        WriteByte((byte)elementType);
        WriteVarint(count);
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            _buffer.Add(b);
        }
    }

    /// <summary>
    /// Writes a struct by merging known fields (ascending IDs) with preserved unknown fields.
    /// </summary>
    public void WriteStruct(UnknownFields unknown, Action<StructWriter> writeKnown)
    {
        ArgumentNullException.ThrowIfNull(unknown);
        ArgumentNullException.ThrowIfNull(writeKnown);

        var pending = unknown.Fields.ToArray();
        Array.Sort(pending, static (left, right) => left.Id.CompareTo(right.Id));

        var writer = new StructWriter(this, pending);
        writeKnown(writer);
        writer.FlushRemaining();
        WriteByte(0x00);
    }

    private void WriteFieldHeader(ushort id, BondType type)
    {
        type.Validate();
        byte typeId = (byte)type;

        if (id <= 5)
        {
            WriteByte((byte)(typeId | (id << 5)));
        }
        else if (id <= 0xFF)
        {
            WriteByte((byte)(typeId | (6 << 5)));
            WriteByte((byte)id);
        }
        else
        {
            WriteByte((byte)(typeId | (7 << 5)));
            WriteByte((byte)(id & 0xFF));
            WriteByte((byte)(id >> 8));
        }
    }

    private void WriteVarint(ulong value)
    {
        do
        {
            byte b = (byte)(value & 0x7F);
            value >>= 7;
            if (value != 0)
            {
                b |= 0x80;
            }

            WriteByte(b);
        }
        while (value != 0);
    }

    public sealed class StructWriter
    {
        private readonly CompactBinaryWriter _writer;
        private readonly UnknownField[] _pending;
        private int _pendingIndex;

        internal StructWriter(CompactBinaryWriter writer, UnknownField[] pending)
        {
            _writer = writer;
            _pending = pending;
        }

        public void Field(ushort id, BondType type, Action<CompactBinaryWriter> writeValue)
        {
            ArgumentNullException.ThrowIfNull(writeValue);
            FlushBefore(id);
            _writer.WriteFieldHeader(id, type);
            writeValue(_writer);
        }

        public void Bool(ushort id, bool value) => Field(id, BondType.Bool, w => w.WriteBool(value));

        public void Int8(ushort id, sbyte value) => Field(id, BondType.Int8, w => w.WriteInt8(value));

        public void Int16(ushort id, short value) => Field(id, BondType.Int16, w => w.WriteInt16(value));

        public void Int32(ushort id, int value) => Field(id, BondType.Int32, w => w.WriteInt32(value));

        public void UInt64(ushort id, ulong value) => Field(id, BondType.UInt64, w => w.WriteUInt64(value));

        public void Struct(ushort id, UnknownFields unknown, Action<StructWriter> writeKnown)
        {
            Field(id, BondType.Struct, w => w.WriteStruct(unknown, writeKnown));
        }

        public void List(ushort id, BondType elementType, uint count, byte[] payload)
        {
            ArgumentNullException.ThrowIfNull(payload);
            Field(id, BondType.List, w =>
            {
                w.WriteListHeader(elementType, count);
                w.WriteBytes(payload);
            });
        }

        internal void FlushRemaining() => FlushBefore(null);

        private void FlushBefore(ushort? id)
        {
            while (_pendingIndex < _pending.Length &&
                   (!id.HasValue || _pending[_pendingIndex].Id < id.Value))
            {
                var field = _pending[_pendingIndex++];
                _writer.WriteFieldHeader(field.Id, field.Type);
                _writer.WriteBytes(field.Value);
            }
        }
    }
}

namespace NightTray.Core;

/// <summary>
/// Outer CloudStore wrapper around one Night Light payload.
/// The wrapper records the last-modified Unix timestamp and embeds the inner Bond payload as a
/// list of signed bytes. Fields at every level that this app does not model are preserved.
/// </summary>
internal sealed class CloudStoreEnvelope
{
    private const ushort OuterContainer = 1;
    private const ushort ContainerModified = 0;
    private const ushort ContainerWrapper = 1;
    private const ushort WrapperPayload = 1;

    public ulong Modified { get; private set; }

    public UnknownFields Outer { get; } = new();

    public UnknownFields Container { get; } = new();

    public UnknownFields Wrapper { get; } = new();

    public static (CloudStoreEnvelope Envelope, byte[] Payload) Decode(byte[] data)
    {
        var reader = new CompactBinaryReader(data);
        reader.ReadMarshaledHeader();

        ContainerData? container = null;
        var outer = new UnknownFields();

        reader.ReadFields((r, id, type) =>
        {
            if (id == OuterContainer)
            {
                CompactBinaryWriter.ExpectType(id, type, BondType.Struct);
                container = ReadContainer(r);
            }
            else
            {
                outer.Capture(r, id, type);
            }
        });
        reader.ExpectEnd();

        if (container is null)
        {
            throw new BondFormatException("CloudStore envelope is missing the payload container");
        }

        var envelope = new CloudStoreEnvelope
        {
            Modified = container.Modified,
        };

        CopyUnknown(envelope.Outer, outer);
        CopyUnknown(envelope.Container, container.Unknown);
        CopyUnknown(envelope.Wrapper, container.WrapperUnknown);
        return (envelope, container.Payload);
    }

    public byte[] Encode(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if ((ulong)payload.Length > uint.MaxValue)
        {
            throw new BondFormatException("Night light payload is too large");
        }

        var writer = new CompactBinaryWriter();
        writer.WriteMarshaledHeader();
        writer.WriteStruct(Outer, outer =>
        {
            outer.Struct(OuterContainer, Container, container =>
            {
                container.UInt64(ContainerModified, Modified);
                container.Struct(ContainerWrapper, Wrapper, wrapper =>
                {
                    wrapper.List(WrapperPayload, BondType.Int8, (uint)payload.Length, payload);
                });
            });
        });
        return writer.ToArray();
    }

    /// <summary>
    /// Computes a new last-modified time as the latest of now, the stored time plus
    /// <paramref name="stepSeconds"/>, and <paramref name="atLeast"/>.
    /// Windows components ignore writes whose timestamp does not exceed what they already applied,
    /// and Windows Settings advances the time by two seconds per write. Saturating arithmetic
    /// mirrors the reference library's behavior near the top of the range.
    /// </summary>
    public ulong Stamp(DateTimeOffset now, ulong stepSeconds, ulong atLeast)
    {
        ulong nowSeconds = now.ToUnixTimeSeconds() > 0 ? (ulong)now.ToUnixTimeSeconds() : 0;
        Modified = Math.Max(nowSeconds, Math.Max(AddSaturating(Modified, stepSeconds), atLeast));
        return Modified;
    }

    private static ulong AddSaturating(ulong left, ulong right)
    {
        return ulong.MaxValue - left < right ? ulong.MaxValue : left + right;
    }

    private static ContainerData ReadContainer(CompactBinaryReader reader)
    {
        ulong? modified = null;
        WrapperData? wrapper = null;
        var unknown = new UnknownFields();

        reader.ReadFields((r, id, type) =>
        {
            switch (id)
            {
                case ContainerModified:
                    CompactBinaryWriter.ExpectType(id, type, BondType.UInt64);
                    modified = r.ReadUInt64();
                    break;
                case ContainerWrapper:
                    CompactBinaryWriter.ExpectType(id, type, BondType.Struct);
                    wrapper = ReadWrapper(r);
                    break;
                default:
                    unknown.Capture(r, id, type);
                    break;
            }
        });

        if (modified is null)
        {
            throw new BondFormatException("CloudStore envelope is missing its timestamp");
        }

        if (wrapper is null)
        {
            throw new BondFormatException("CloudStore envelope is missing its data wrapper");
        }

        return new ContainerData(modified.Value, wrapper.Value.Payload, unknown, wrapper.Value.Unknown);
    }

    private static WrapperData ReadWrapper(CompactBinaryReader reader)
    {
        byte[]? payload = null;
        var unknown = new UnknownFields();

        reader.ReadFields((r, id, type) =>
        {
            if (id == WrapperPayload)
            {
                CompactBinaryWriter.ExpectType(id, type, BondType.List);
                var (elementType, count) = r.ReadListHeader();
                if (elementType != BondType.Int8)
                {
                    throw new BondFormatException(
                        $"CloudStore payload list has element type {elementType}, expected Int8");
                }

                if (count > int.MaxValue)
                {
                    throw new BondFormatException("CloudStore payload list is too large");
                }

                payload = r.ReadBytes((int)count);
            }
            else
            {
                unknown.Capture(r, id, type);
            }
        });

        if (payload is null)
        {
            throw new BondFormatException("CloudStore envelope is missing its payload");
        }

        return new WrapperData(payload, unknown);
    }

    private static void CopyUnknown(UnknownFields target, UnknownFields source)
    {
        foreach (var field in source.Fields)
        {
            target.CaptureCopy(field);
        }
    }

    private sealed record ContainerData(
        ulong Modified,
        byte[] Payload,
        UnknownFields Unknown,
        UnknownFields WrapperUnknown);

    private readonly record struct WrapperData(byte[] Payload, UnknownFields Unknown);
}

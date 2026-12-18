namespace NightTray.Core;

public enum NightLightErrorKind
{
    Unsupported,
    NotFound,
    Registry,
    Decode,
    Encode,
    InvalidInput,
    PreviewCleanup,
}

public sealed class NightLightException : Exception
{
    public NightLightException(NightLightErrorKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public NightLightErrorKind Kind { get; }
}

/// <summary>
/// Night Light settings: the schedule, color temperature, and preview flag. The schedule fields
/// and any fields unknown to this version are preserved byte-for-byte.
/// </summary>
public sealed class SettingsRecord
{
    public const int MinimumKelvin = 1200;
    public const int MaximumKelvin = 6500;

    private const ushort ColorTemperatureField = 40;
    private const ushort PreviewingField = 70;

    private readonly CloudStoreEnvelope _envelope;
    private readonly UnknownFields _otherFields = new();
    private int? _colorTemperatureKelvin;
    private bool _previewing;

    private SettingsRecord(CloudStoreEnvelope envelope)
    {
        _envelope = envelope;
    }

    public int? ColorTemperatureKelvin => _colorTemperatureKelvin;

    public bool IsPreviewing => _previewing;

    public ulong ModifiedUnixSeconds => _envelope.Modified;

    public static SettingsRecord FromBytes(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var (envelope, payload) = CloudStoreEnvelope.Decode(data);
        var reader = new CompactBinaryReader(payload);
        reader.ReadMarshaledHeader();

        var record = new SettingsRecord(envelope);
        reader.ReadFields((r, id, type) =>
        {
            switch (id)
            {
                case ColorTemperatureField:
                    CompactBinaryWriter.ExpectType(id, type, BondType.Int16);
                    record._colorTemperatureKelvin = r.ReadInt16();
                    break;
                case PreviewingField:
                    CompactBinaryWriter.ExpectType(id, type, BondType.Bool);
                    record._previewing = r.ReadBool();
                    break;
                default:
                    record._otherFields.Capture(r, id, type);
                    break;
            }
        });
        reader.ExpectEnd();
        return record;
    }

    public byte[] ToBytes()
    {
        var writer = new CompactBinaryWriter();
        writer.WriteMarshaledHeader();
        writer.WriteStruct(_otherFields, fields =>
        {
            if (_colorTemperatureKelvin is int kelvin)
            {
                fields.Int16(ColorTemperatureField, unchecked((short)kelvin));
            }

            if (_previewing)
            {
                fields.Bool(PreviewingField, true);
            }
        });
        return _envelope.Encode(writer.ToArray());
    }

    public void SetColorTemperature(int kelvin)
    {
        if (kelvin is < MinimumKelvin or > MaximumKelvin)
        {
            throw new NightLightException(
                NightLightErrorKind.InvalidInput,
                $"color temperature {kelvin}K is outside {MinimumKelvin}K-{MaximumKelvin}K");
        }

        _colorTemperatureKelvin = kelvin;
    }

    public void SetPreviewing(bool previewing)
    {
        _previewing = previewing;
    }

    internal ulong Stamp(DateTimeOffset now, ulong stepSeconds, ulong atLeast)
    {
        return _envelope.Stamp(now, stepSeconds, atLeast);
    }
}

/// <summary>
/// Night Light on/off state. The status field being present means Night Light is on now. Unknown
/// fields are preserved byte-for-byte.
/// </summary>
public sealed class StateRecord
{
    private const ushort StatusField = 0;
    private const ushort TransitionCauseField = 10;
    private const ushort LastTransitionField = 20;
    private const ushort UsableField = 30;

    private const int ManualTransitionCause = 1;

    private readonly CloudStoreEnvelope _envelope;
    private readonly UnknownFields _otherFields = new();
    private int? _status;
    private int _transitionCause;
    private ulong _lastTransitionFileTime;
    private bool? _isUsable;

    private StateRecord(CloudStoreEnvelope envelope)
    {
        _envelope = envelope;
    }

    public bool IsActive => _status.HasValue;

    public bool IsUsable => _isUsable ?? true;

    public int TransitionCause => _transitionCause;

    public bool IsManualTransition => _transitionCause != 0;

    public ulong LastTransitionFileTime => _lastTransitionFileTime;

    public ulong ModifiedUnixSeconds => _envelope.Modified;

    public static StateRecord FromBytes(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var (envelope, payload) = CloudStoreEnvelope.Decode(data);
        var reader = new CompactBinaryReader(payload);
        reader.ReadMarshaledHeader();

        var record = new StateRecord(envelope);
        reader.ReadFields((r, id, type) =>
        {
            switch (id)
            {
                case StatusField:
                    CompactBinaryWriter.ExpectType(id, type, BondType.Int32);
                    record._status = r.ReadInt32();
                    break;
                case TransitionCauseField:
                    CompactBinaryWriter.ExpectType(id, type, BondType.Int32);
                    record._transitionCause = r.ReadInt32();
                    break;
                case LastTransitionField:
                    CompactBinaryWriter.ExpectType(id, type, BondType.UInt64);
                    record._lastTransitionFileTime = r.ReadUInt64();
                    break;
                case UsableField:
                    CompactBinaryWriter.ExpectType(id, type, BondType.Bool);
                    record._isUsable = r.ReadBool();
                    break;
                default:
                    record._otherFields.Capture(r, id, type);
                    break;
            }
        });
        reader.ExpectEnd();
        return record;
    }

    public byte[] ToBytes()
    {
        var writer = new CompactBinaryWriter();
        writer.WriteMarshaledHeader();
        writer.WriteStruct(_otherFields, fields =>
        {
            if (_status is int status)
            {
                fields.Int32(StatusField, status);
            }

            if (_transitionCause != 0)
            {
                fields.Int32(TransitionCauseField, _transitionCause);
            }

            if (_lastTransitionFileTime != 0)
            {
                fields.UInt64(LastTransitionField, _lastTransitionFileTime);
            }

            if (_isUsable is bool usable)
            {
                fields.Bool(UsableField, usable);
            }
        });
        return _envelope.Encode(writer.ToArray());
    }

    public void SetActive(bool active)
    {
        if (active)
        {
            _status ??= 0;
        }
        else
        {
            _status = null;
        }
    }

    public void MarkManualTransition(DateTimeOffset now)
    {
        _transitionCause = ManualTransitionCause;
        _lastTransitionFileTime = unchecked((ulong)now.UtcDateTime.ToFileTimeUtc());
    }

    internal ulong Stamp(DateTimeOffset now, ulong stepSeconds, ulong atLeast)
    {
        return _envelope.Stamp(now, stepSeconds, atLeast);
    }
}

using NightTray.Core;

namespace NightTray.Tests;

internal sealed class MemoryStore : INightLightStore
{
    private readonly object _gate = new();
    private readonly byte[]?[] _values = new byte[]?[2];
    private readonly List<(NightLightRegistryRecord Record, byte[] Data)> _writes = [];
    private readonly Queue<Func<NightLightRegistryRecord, Exception?>> _readFaults = new();
    private readonly Queue<Func<NightLightRegistryRecord, byte[], Exception?>> _writeFaults = new();
    private readonly Queue<Func<NightLightRegistryRecord, byte[]?>> _readOverrides = new();
    private Action<NightLightRegistryRecord>? _beforeRead;
    private Action<NightLightRegistryRecord, byte[]>? _beforeWrite;
    private int _readCount;

    public int ReadCount
    {
        get
        {
            lock (_gate)
            {
                return _readCount;
            }
        }
    }

    public IReadOnlyList<(NightLightRegistryRecord Record, byte[] Data)> Writes
    {
        get
        {
            lock (_gate)
            {
                return _writes.ToArray();
            }
        }
    }

    public MemoryStore With(NightLightRegistryRecord record, byte[] data)
    {
        lock (_gate)
        {
            _values[(int)record] = data.ToArray();
        }

        return this;
    }

    public MemoryStore With(NightLightRegistryRecord record, string hex)
    {
        return With(record, Convert.FromHexString(hex));
    }

    public void EnqueueReadFault(Func<NightLightRegistryRecord, Exception?> fault)
    {
        lock (_gate)
        {
            _readFaults.Enqueue(fault);
        }
    }

    public void EnqueueWriteFault(Func<NightLightRegistryRecord, byte[], Exception?> fault)
    {
        lock (_gate)
        {
            _writeFaults.Enqueue(fault);
        }
    }

    public void EnqueueReadOverride(Func<NightLightRegistryRecord, byte[]?> reader)
    {
        lock (_gate)
        {
            _readOverrides.Enqueue(reader);
        }
    }

    public void SetBeforeRead(Action<NightLightRegistryRecord>? hook)
    {
        lock (_gate)
        {
            _beforeRead = hook;
        }
    }

    public void SetBeforeWrite(Action<NightLightRegistryRecord, byte[]>? hook)
    {
        lock (_gate)
        {
            _beforeWrite = hook;
        }
    }

    public byte[] Read(NightLightRegistryRecord record)
    {
        Action<NightLightRegistryRecord>? hook;
        lock (_gate)
        {
            hook = _beforeRead;
        }

        hook?.Invoke(record);

        lock (_gate)
        {
            _readCount++;
            if (_readFaults.Count > 0)
            {
                var ex = _readFaults.Dequeue()(record);
                if (ex is not null)
                {
                    throw ex;
                }
            }

            if (_readOverrides.Count > 0)
            {
                var custom = _readOverrides.Dequeue()(record);
                if (custom is not null)
                {
                    return custom.ToArray();
                }
            }

            return _values[(int)record] is { } data
                ? data.ToArray()
                : throw new NightLightException(
                    NightLightErrorKind.NotFound,
                    $"Night light {record.ToString().ToLowerInvariant()} value was not found");
        }
    }

    public void Write(NightLightRegistryRecord record, byte[] data)
    {
        Action<NightLightRegistryRecord, byte[]>? hook;
        lock (_gate)
        {
            hook = _beforeWrite;
        }

        hook?.Invoke(record, data);

        lock (_gate)
        {
            if (_writeFaults.Count > 0)
            {
                var ex = _writeFaults.Dequeue()(record, data);
                if (ex is not null)
                {
                    throw ex;
                }
            }

            var copy = data.ToArray();
            _values[(int)record] = copy;
            _writes.Add((record, copy));
        }
    }

    public byte[]? Raw(NightLightRegistryRecord record)
    {
        lock (_gate)
        {
            return _values[(int)record]?.ToArray();
        }
    }

    public void ClearWrites()
    {
        lock (_gate)
        {
            _writes.Clear();
        }
    }

    public void ReplaceWithoutLogging(NightLightRegistryRecord record, byte[] data)
    {
        lock (_gate)
        {
            _values[(int)record] = data.ToArray();
        }
    }
}

internal sealed class FakeClock
{
    private DateTimeOffset _now;

    public FakeClock(DateTimeOffset now)
    {
        _now = now;
    }

    public DateTimeOffset Now() => _now;

    public void Advance(TimeSpan span)
    {
        _now += span;
    }
}

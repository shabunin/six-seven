#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media.Composition;

namespace Portable.Composition;

/// <summary>Commands in the order they were given, each with the object it needs, if any.</summary>
internal sealed unsafe class Batch : IDisposable
{
    private byte* _data;
    private int _size, _room;
    private int _open = -1;
    private readonly List<object?> _objects = [];

    [StructLayout(LayoutKind.Sequential)]
    private struct Head { public int Size, Object; }

    public bool IsEmpty => _size == 0;

    public void Begin(byte* command, int size, int more, object? with = null)
    {
        Room(sizeof(Head) + size + more + 8);
        _open = _size;
        var h = (Head*)(_data + _size);
        (h->Size, h->Object) = (0, with == null ? -1 : _objects.Count);
        if (with != null) _objects.Add(with);
        _size += sizeof(Head);
        Append(command, size);
    }

    public void Append(byte* data, int size)
    {
        Room(size + 8);
        Buffer.MemoryCopy(data, _data + _size, _room - _size, size);
        _size += size;
    }

    public void End()
    {
        if (_open < 0) return;
        ((Head*)(_data + _open))->Size = _size - _open - sizeof(Head);
        _size = _size + 7 & ~7;
        _open = -1;
    }

    public void Add<T>(T command, object? with = null) where T : unmanaged
    {
        Begin((byte*)&command, sizeof(T), 0, with);
        End();
    }

    private void Room(int more)
    {
        if (_size + more <= _room) return;
        _room = Math.Max(_size + more, Math.Max(4096, _room * 2));
        _data = (byte*)NativeMemory.Realloc(_data, (nuint)_room);
    }

    public delegate void Visitor(byte* command, int size, object? with);

    public void Each(Visitor visit)
    {
        for (var at = 0; at < _size;)
        {
            var h = (Head*)(_data + at);
            visit(_data + at + sizeof(Head), h->Size, h->Object < 0 ? null : _objects[h->Object]);
            at = at + sizeof(Head) + h->Size + 7 & ~7;
        }
    }

    public void Clear()
    {
        _size = 0;
        _objects.Clear();
    }

    public void Dispose()
    {
        NativeMemory.Free(_data);
        _data = null;
        _size = _room = 0;
    }
}

/// <summary>What joins the channels that show their pictures together.</summary>
internal sealed class Connection(bool isSynchronous)
{
    public readonly bool IsSynchronous = isSynchronous;
    public readonly List<Channel> Channels = [];
}

/// <summary>
/// The line from the visual tree to the renderer. The upper side counts the handles and writes commands down,
/// the lower side gets them when the channel is committed and keeps the resources.
/// </summary>
internal sealed unsafe class Channel(Connection connection)
{
    private readonly Dictionary<uint, int> _counts = [];
    private readonly Stack<uint> _free = [];
    private uint _last;
    private Batch _now = new(), _closed = new();
    private bool _hasClosed;

    private readonly Dictionary<uint, Resource> _table = [];
    private readonly Queue<DUCE.MilMessage.Message> _messages = [];
    private (nint Window, int Message) _tell;

    public Connection Connection { get; } = connection;
    public bool WantsNews { get; set; }

    private struct Create { public MILCMD Type; public uint Handle; public DUCE.ResourceType Kind; }
    private struct Delete { public MILCMD Type; public uint Handle; }

    // The upper side.

    public bool CreateOrAddRef(DUCE.ResourceType kind, ref uint handle)
    {
        lock (Engine.Lock)
        {
            if (handle != 0)
            {
                _counts[handle]++;
                return false;
            }
            handle = New();
            _now.Add(new Create { Type = MILCMD.MilCmdChannelCreateResource, Handle = handle, Kind = kind });
            return true;
        }
    }

    private uint New()
    {
        var n = _free.Count > 0 ? _free.Pop() : ++_last;
        _counts[n] = 1;
        return n;
    }

    public uint Duplicate(uint handle, Channel to)
    {
        lock (Engine.Lock)
        {
            var n = to.New();
            _now.Add(new Delete { Type = MILCMD.MilCmdChannelDuplicateHandle, Handle = handle }, (to, n));
            return n;
        }
    }

    public bool Release(uint handle)
    {
        lock (Engine.Lock)
        {
            if (!_counts.TryGetValue(handle, out var n)) return true;
            if (n > 1) { _counts[handle] = n - 1; return false; }
            _counts.Remove(handle);
            _now.Add(new Delete { Type = MILCMD.MilCmdChannelDeleteResource, Handle = handle });
            return true;
        }
    }

    public int CountOf(uint handle) { lock (Engine.Lock) return _counts.GetValueOrDefault(handle); }

    public void Send(byte* command, int size, object? with = null)
    {
        lock (Engine.Lock)
        {
            _now.Begin(command, size, 0, with);
            _now.End();
        }
    }
    public void Begin(byte* command, int size, int more) { lock (Engine.Lock) _now.Begin(command, size, more); }
    public void Append(byte* data, int size) { lock (Engine.Lock) _now.Append(data, size); }
    public void End() { lock (Engine.Lock) _now.End(); }

    public void CloseBatch()
    {
        lock (Engine.Lock)
        {
            if (_now.IsEmpty) return;
            if (_hasClosed) Apply();
            (_now, _closed) = (_closed, _now);
            _hasClosed = true;
        }
    }

    public void Commit()
    {
        bool tell;
        lock (Engine.Lock)
        {
            Apply();
            (tell, _tellShown) = (_tellShown, false);
        }
        if (!Connection.IsSynchronous) Engine.Show();
        if (tell) TellShown();
    }

    private void Apply()
    {
        if (!_hasClosed) return;
        _hasClosed = false;
        var batch = _closed;
        batch.Each(Take);
        batch.Clear();
    }

    public void Close()
    {
        lock (Engine.Lock)
        {
            Connection.Channels.Remove(this);
            foreach (var r in _table.Values) r.Release();
            _table.Clear();
            _now.Dispose();
            _closed.Dispose();
        }
    }

    // The lower side.

    public T? Find<T>(uint handle) where T : Resource => handle != 0 && _table.TryGetValue(handle, out var r) ? r as T : null;

    private void Take(byte* command, int size, object? with)
    {
        var kind = *(MILCMD*)command;
        var handle = size >= 8 ? ((uint*)command)[1] : 0;
        switch (kind)
        {
            case MILCMD.MilCmdChannelCreateResource:
                _table[handle] = Resource.Make(((Create*)command)->Kind);
                break;
            case MILCMD.MilCmdChannelDeleteResource:
                if (_table.Remove(handle, out var old)) old.Release();
                // Not sooner: another channel could have put something there that this would take away.
                _free.Push(handle);
                break;
            case MILCMD.MilCmdChannelDuplicateHandle:
            {
                var (to, n) = ((Channel, uint))with!;
                if (_table.TryGetValue(handle, out var r)) to._table[n] = r.AddRef();
                break;
            }
            case MILCMD.MilCmdPartitionRegisterForNotifications:
                WantsNews = handle != 0;
                break;
            case MILCMD.MilCmdChannelRequestTier:
            {
                var m = new DUCE.MilMessage.Message { Type = DUCE.MilMessage.Type.Caps };
                m.Caps.CommonMinimumCaps = 0;
                m.Caps.DisplayUniqueness = 1;
                m.Caps.Caps = new MilGraphicsAccelerationCaps { TierValue = 2 << 16, HasWDDMSupport = 1, PixelShaderVersion = 0xFFFF0300, VertexShaderVersion = 0xFFFE0300, MaxTextureWidth = 16384, MaxTextureHeight = 16384, BitsPerPixel = 32, HasSSE2Support = 1, MaxPixelShader30InstructionSlots = 512 };
                Tell(m);
                break;
            }
            case MILCMD.MilCmdPartitionSetVBlankSyncMode:
            {
                var m = new DUCE.MilMessage.Message { Type = DUCE.MilMessage.Type.SyncModeStatus };
                m.SyncModeStatus.Enabled = 0; // A success: from now on every frame is followed by the news that it is shown.
                Tell(m);
                break;
            }
            case MILCMD.MilCmdPartitionNotifyPresent:
                _tellShown = true;
                break;
            case MILCMD.MilCmdPartitionNotifyPolicyChangeForNonInteractiveMode or MILCMD.MilCmdInvalid:
                break;
            default:
                if (_table.TryGetValue(handle, out var target)) target.Take(kind, command, size, this, with);
                break;
        }
    }

    // News for the upper side.

    private bool _tellShown;

    /// <summary>The frame is on its way to the screen. WPF takes the time of the last refresh and plans the next frame by it.</summary>
    private void TellShown()
    {
        var rate = Math.Clamp(Portable.Windows.Host.Current.FrameRate, 1, 1000);
        var each = System.Diagnostics.Stopwatch.Frequency / rate;
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var m = new DUCE.MilMessage.Message { Type = DUCE.MilMessage.Type.Presented };
        m.Presented.PresentationResults = MIL_PRESENTATION_RESULTS.MIL_PRESENTATION_DWM;
        m.Presented.RefreshRate = rate;
        m.Presented.PresentationTime = now - now % each;
        lock (Engine.Lock) Tell(m);
    }

    private void Tell(in DUCE.MilMessage.Message m)
    {
        _messages.Enqueue(m);
        // The window may be gone already when the program ends.
        Portable.Windows.Window.Find(_tell.Window)?.Post(_tell.Message, 0, 0);
    }

    public void TellWindow(nint window, int message)
    {
        lock (Engine.Lock) _tell = (window, message);
    }

    public bool Next(out DUCE.MilMessage.Message message)
    {
        lock (Engine.Lock) return _messages.TryDequeue(out message);
    }
}

internal static class Engine
{
    public static readonly object Lock = new();

    /// <summary>What has to be drawn anew.</summary>
    public static readonly HashSet<Target> Dirty = [];

    /// <summary>Draws the windows that changed.</summary>
    public static void Show()
    {
        List<WindowTarget> all;
        lock (Lock)
        {
            all = [];
            foreach (var t in Dirty)
                if (t is WindowTarget w) all.Add(w);
            foreach (var t in all) Dirty.Remove(t);
        }
        foreach (var t in all) t.Show();
    }

    /// <summary>Draws the pictures of one connection at once, for whoever waits for them.</summary>
    public static void Present()
    {
        lock (Lock)
        {
            var all = new List<BitmapTarget>();
            foreach (var t in Dirty)
                if (t is BitmapTarget b) all.Add(b);
            foreach (var t in all)
            {
                Dirty.Remove(t);
                t.Draw();
            }
        }
        Show();
    }
}

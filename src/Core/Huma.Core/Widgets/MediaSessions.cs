using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Huma.Core.Widgets;

/// <summary>What plays now, as the app playing it tells Windows (the media keys' overlay shows the same).</summary>
internal sealed record NowPlayingInfo(
    string App, string Title, string Artist, string Album, int Status,
    bool CanPrevious, bool CanNext, bool CanToggle,
    TimeSpan Position, TimeSpan Length, DateTime PositionAt, byte[]? Art)
{
    public const int Playing = 4, Paused = 5;

    public bool IsPlaying => Status == Playing;

    /// <summary>The app lets the position be changed.</summary>
    public bool CanSeek { get; init; }

    /// <summary>In any order; null: the app doesn't offer it.</summary>
    public bool? Shuffle { get; init; }

    /// <summary>What plays again; null: the app doesn't offer it.</summary>
    public MediaRepeat? Repeat { get; init; }

    /// <summary>What the repeat button goes to: everything, this one, nothing.</summary>
    public static MediaRepeat After(MediaRepeat repeat) => repeat switch { MediaRepeat.None => MediaRepeat.All, MediaRepeat.All => MediaRepeat.One, _ => MediaRepeat.None };

    /// <summary>The same piece from the same app (its picture can come a moment later).</summary>
    public string Key => App + "\n" + Title + "\n" + Artist;

    /// <summary>Where it is now: the app tells its position now and then, so it runs on in between.</summary>
    public TimeSpan PositionNow(DateTime utcNow)
    {
        if (!IsPlaying || Length <= TimeSpan.Zero || PositionAt == default) return Position;
        var now = Position + (utcNow - PositionAt);
        return now > Length ? Length : now < TimeSpan.Zero ? TimeSpan.Zero : now;
    }
}

internal enum MediaCommand { Previous, PlayPause, Next, Shuffle, Repeat, Seek }

/// <summary>Windows' own values (MediaPlaybackAutoRepeatMode).</summary>
internal enum MediaRepeat { None, One, All }

/// <summary>
/// Windows' media sessions (GlobalSystemMediaTransportControlsSessionManager) through their ABI,
/// called by hand: the WinRT projection would bring a 25 MB library for a handful of calls. All of
/// it runs on one MTA thread of its own, which goes (with the session manager) after half a minute
/// with nothing asked.
/// </summary>
internal static unsafe class MediaSessions
{
    private const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
    private static readonly Guid IID_ManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid IID_AsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private static readonly Guid IID_IStream = new("0000000c-0000-0000-C000-000000000046");

    // Every WinRT interface starts with IUnknown's 3 and IInspectable's 3: its own methods from slot 6.
    private const int ManagerStatics_RequestAsync = 6;
    private const int Manager_GetCurrentSession = 6, Manager_GetSessions = 7;
    private const int Vector_GetAt = 6, Vector_Size = 7;
    private const int Session_AppId = 6, Session_MediaPropertiesAsync = 7, Session_Timeline = 8, Session_PlaybackInfo = 9;
    private const int Session_SkipNext = 16, Session_SkipPrevious = 17, Session_TogglePlayPause = 20;
    private const int Session_ChangeRepeat = 21, Session_ChangeShuffle = 23, Session_ChangePosition = 24;
    private const int Media_Title = 6, Media_AlbumArtist = 8, Media_Artist = 9, Media_AlbumTitle = 10, Media_Thumbnail = 15;
    private const int Playback_Controls = 6, Playback_Status = 7, Playback_Repeat = 9, Playback_Shuffle = 11, Reference_Value = 6;
    private const int Controls_Next = 12, Controls_Previous = 13, Controls_PlayPauseToggle = 16, Controls_Shuffle = 17, Controls_Repeat = 18, Controls_Position = 20;
    private const int Timeline_Start = 6, Timeline_End = 7, Timeline_Position = 10, Timeline_LastUpdated = 11;
    private const int AsyncInfo_Status = 7, AsyncInfo_Cancel = 9, AsyncOperation_GetResults = 8;
    private const int StreamReference_OpenReadAsync = 6, IStream_Read = 3;
    private const int MostArt = 4 * 1024 * 1024;

    private static readonly BlockingCollection<Action> Jobs = new();
    private static readonly object Lock = new();
    private static Thread? _worker;

    // The worker's own: the manager, and the picture of what plays (read once a piece).
    private static IntPtr _manager;
    private static string? _artKey;
    private static byte[]? _art;
    private static int _artTries;

    /// <summary>What plays now; null when nothing does (or Windows couldn't say).</summary>
    public static Task<NowPlayingInfo?> ReadAsync() => OnWorker(Read, null);

    /// <summary>Sends <paramref name="command"/> to <paramref name="app"/>'s session (not whichever is current: it may have just changed).</summary>
    /// <param name="value">Shuffle: 1 or 0; repeat: a <see cref="MediaRepeat"/>; seek: the position, in ticks from the start.</param>
    public static Task<bool> SendAsync(MediaCommand command, string app, long value = 0) => OnWorker(() => Send(command, app, value), false);

    private static Task<T> OnWorker<T>(Func<T> work, T failed)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Lock)
        {
            Jobs.Add(() =>
            {
                try { done.TrySetResult(work()); }
                catch (Exception ex)
                {
                    Log.Error("Reading what plays failed", ex);
                    Forget();
                    done.TrySetResult(failed);
                }
            });
            if (_worker is null)
            {
                _worker = new Thread(Work) { IsBackground = true, Name = "HUMA media", Priority = ThreadPriority.BelowNormal };
                _worker.SetApartmentState(ApartmentState.MTA);
                _worker.Start();
            }
        }
        return done.Task;
    }

    private static void Work()
    {
        RoInitialize(1); // multithreaded
        while (true)
        {
            if (Jobs.TryTake(out var job, TimeSpan.FromSeconds(30)))
            {
                job();
                continue;
            }
            lock (Lock)
            {
                if (Jobs.Count > 0) continue;
                Forget();
                _art = null;
                _artKey = null;
                _worker = null;
                RoUninitialize();
                return;
            }
        }
    }

    /// <summary>Lets the manager go (it's asked for again next time: Windows' media service may have restarted).</summary>
    private static void Forget()
    {
        Release(_manager);
        _manager = IntPtr.Zero;
    }

    private static IntPtr Manager()
    {
        if (_manager != IntPtr.Zero) return _manager;
        if (WindowsCreateString(ManagerClass, ManagerClass.Length, out var name) != 0) return IntPtr.Zero;
        IntPtr statics;
        try
        {
            var iid = IID_ManagerStatics;
            if (RoGetActivationFactory(name, ref iid, out statics) != 0) return IntPtr.Zero;
        }
        finally
        {
            WindowsDeleteString(name);
        }
        try
        {
            if (Ptr(statics, ManagerStatics_RequestAsync, out var op) != 0) return IntPtr.Zero;
            _manager = Await(op);
            return _manager;
        }
        finally
        {
            Release(statics);
        }
    }

    private static IntPtr CurrentSession()
    {
        var manager = Manager();
        if (manager == IntPtr.Zero) return IntPtr.Zero;
        if (Ptr(manager, Manager_GetCurrentSession, out var session) == 0) return session;
        Forget();
        return IntPtr.Zero;
    }

    private static NowPlayingInfo? Read()
    {
        var session = CurrentSession();
        if (session == IntPtr.Zero) return null;
        try
        {
            var app = Text(session, Session_AppId);
            string title = "", artist = "", album = "";
            IntPtr thumbnail = IntPtr.Zero;
            if (Ptr(session, Session_MediaPropertiesAsync, out var op) == 0 && Await(op) is var media && media != IntPtr.Zero)
            {
                try
                {
                    title = Text(media, Media_Title);
                    artist = Text(media, Media_Artist);
                    if (artist.Length == 0) artist = Text(media, Media_AlbumArtist);
                    album = Text(media, Media_AlbumTitle);
                    Ptr(media, Media_Thumbnail, out thumbnail);
                }
                finally
                {
                    Release(media);
                }
            }

            int status = 0;
            bool previous = false, next = false, toggle = false, seek = false;
            bool? shuffle = null;
            MediaRepeat? repeat = null;
            if (Ptr(session, Session_PlaybackInfo, out var playback) == 0 && playback != IntPtr.Zero)
            {
                try
                {
                    Int(playback, Playback_Status, out status);
                    if (Ptr(playback, Playback_Controls, out var controls) == 0 && controls != IntPtr.Zero)
                    {
                        try
                        {
                            previous = Bool(controls, Controls_Previous);
                            next = Bool(controls, Controls_Next);
                            toggle = Bool(controls, Controls_PlayPauseToggle);
                            seek = Bool(controls, Controls_Position);
                            if (Bool(controls, Controls_Shuffle)) shuffle = Referred(playback, Playback_Shuffle, Bool);
                            if (Bool(controls, Controls_Repeat)) repeat = Referred(playback, Playback_Repeat, (r, slot) => Int(r, slot, out var mode) == 0 ? (MediaRepeat)mode : MediaRepeat.None);
                        }
                        finally
                        {
                            Release(controls);
                        }
                    }
                }
                finally
                {
                    Release(playback);
                }
            }

            TimeSpan position = TimeSpan.Zero, length = TimeSpan.Zero;
            var at = default(DateTime);
            if (Ptr(session, Session_Timeline, out var timeline) == 0 && timeline != IntPtr.Zero)
            {
                try
                {
                    Long(timeline, Timeline_Start, out var start);
                    Long(timeline, Timeline_End, out var end);
                    Long(timeline, Timeline_Position, out var where);
                    Long(timeline, Timeline_LastUpdated, out var updated);
                    if (end > start)
                    {
                        length = TimeSpan.FromTicks(end - start);
                        position = TimeSpan.FromTicks(Math.Clamp(where - start, 0, end - start));
                        if (updated > 0) at = DateTime.FromFileTimeUtc(updated);
                    }
                }
                finally
                {
                    Release(timeline);
                }
            }

            var key = app + "\n" + title + "\n" + artist;
            if (key != _artKey)
            {
                _artKey = key;
                _art = null;
                _artTries = 0;
            }
            // The picture is read once a piece; apps often give it a moment after the title.
            if (_art is null && thumbnail != IntPtr.Zero && _artTries < 3)
            {
                _artTries++;
                _art = ReadArt(thumbnail);
            }
            Release(thumbnail);
            if (title.Length == 0 && artist.Length == 0 && status is not (NowPlayingInfo.Playing or NowPlayingInfo.Paused)) return null;
            return new NowPlayingInfo(app, title, artist, album, status, previous, next, toggle, position, length, at, _art) { CanSeek = seek, Shuffle = shuffle, Repeat = repeat };
        }
        finally
        {
            Release(session);
        }
    }

    private static byte[]? ReadArt(IntPtr reference)
    {
        if (Ptr(reference, StreamReference_OpenReadAsync, out var op) != 0) return null;
        var random = Await(op);
        if (random == IntPtr.Zero) return null;
        IntPtr stream;
        try
        {
            var iid = IID_IStream;
            if (CreateStreamOverRandomAccessStream(random, ref iid, out stream) != 0) return null;
        }
        finally
        {
            Release(random);
        }
        try
        {
            using var bytes = new MemoryStream();
            var buffer = new byte[64 * 1024];
            var read = ((delegate* unmanaged[Stdcall]<IntPtr, byte*, uint, uint*, int>)Slot(stream, IStream_Read));
            while (bytes.Length < MostArt)
            {
                uint got = 0;
                int hr;
                fixed (byte* b = buffer) hr = read(stream, b, (uint)buffer.Length, &got);
                if (hr < 0) return null;
                if (got == 0) break;
                bytes.Write(buffer, 0, (int)got);
                if (hr == 1) break; // S_FALSE: the end
            }
            return bytes.Length is > 0 and < MostArt ? bytes.ToArray() : null;
        }
        finally
        {
            Release(stream);
        }
    }

    /// <summary>The session of <paramref name="app"/> (its AppUserModelID); zero if it has none now.</summary>
    private static IntPtr SessionOf(string app)
    {
        var manager = Manager();
        if (manager == IntPtr.Zero || Ptr(manager, Manager_GetSessions, out var sessions) != 0 || sessions == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            if (Int(sessions, Vector_Size, out var count) != 0) return IntPtr.Zero;
            for (var i = 0; i < count; i++)
            {
                IntPtr session = IntPtr.Zero;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(sessions, Vector_GetAt))(sessions, (uint)i, &session) != 0 || session == IntPtr.Zero) continue;
                if (Text(session, Session_AppId) == app) return session;
                Release(session);
            }
            return IntPtr.Zero;
        }
        finally
        {
            Release(sessions);
        }
    }

    /// <summary>The value an IReference property holds; the type's own default if it holds none.</summary>
    private static T Referred<T>(IntPtr obj, int slot, Func<IntPtr, int, T> read) where T : struct
    {
        if (Ptr(obj, slot, out var reference) != 0 || reference == IntPtr.Zero) return default;
        try
        {
            return read(reference, Reference_Value);
        }
        finally
        {
            Release(reference);
        }
    }

    private static bool Send(MediaCommand command, string app, long value)
    {
        var session = SessionOf(app);
        if (session == IntPtr.Zero) return false;
        try
        {
            IntPtr op = IntPtr.Zero;
            var hr = command switch
            {
                MediaCommand.Previous => Ptr(session, Session_SkipPrevious, out op),
                MediaCommand.Next => Ptr(session, Session_SkipNext, out op),
                MediaCommand.Shuffle => ((delegate* unmanaged[Stdcall]<IntPtr, byte, IntPtr*, int>)Slot(session, Session_ChangeShuffle))(session, (byte)(value != 0 ? 1 : 0), &op),
                MediaCommand.Repeat => ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Slot(session, Session_ChangeRepeat))(session, (int)value, &op),
                MediaCommand.Seek => ((delegate* unmanaged[Stdcall]<IntPtr, long, IntPtr*, int>)Slot(session, Session_ChangePosition))(session, Start(session) + value, &op),
                _ => Ptr(session, Session_TogglePlayPause, out op),
            };
            if (hr != 0) return false;
            return Await(op, results: false) != IntPtr.Zero; // its answer is a boolean, not an object: not asked for
        }
        finally
        {
            Release(session);
        }
    }

    /// <summary>Where the piece starts on the app's own timeline (not always 0: live streams).</summary>
    private static long Start(IntPtr session)
    {
        if (Ptr(session, Session_Timeline, out var timeline) != 0 || timeline == IntPtr.Zero) return 0;
        Long(timeline, Timeline_Start, out var start);
        Release(timeline);
        return start;
    }

    /// <summary>
    /// Waits (a little) for an IAsyncOperation and gives its result, releasing the operation;
    /// zero if it failed, was cancelled or took too long. Without <paramref name="results"/>, only
    /// whether it completed (one, not a pointer).
    /// </summary>
    private static IntPtr Await(IntPtr operation, bool results = true, int mostMilliseconds = 3000)
    {
        if (operation == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            if (QueryInterface(operation, IID_AsyncInfo, out var info) != 0) return IntPtr.Zero;
            try
            {
                var clock = Stopwatch.StartNew();
                while (true)
                {
                    if (Int(info, AsyncInfo_Status, out var status) != 0) return IntPtr.Zero;
                    if (status == 1) break; // completed
                    if (status != 0) return IntPtr.Zero; // cancelled or failed
                    if (clock.ElapsedMilliseconds > mostMilliseconds)
                    {
                        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(info, AsyncInfo_Cancel))(info);
                        return IntPtr.Zero;
                    }
                    Thread.Sleep(10);
                }
            }
            finally
            {
                Release(info);
            }
            if (!results) return 1;
            return Ptr(operation, AsyncOperation_GetResults, out var result) == 0 ? result : IntPtr.Zero;
        }
        finally
        {
            Release(operation);
        }
    }

    // ------------------------------------------------------------ calls by slot

    private static void* Slot(IntPtr obj, int slot) => (*(void***)obj)[slot];

    private static int Ptr(IntPtr obj, int slot, out IntPtr value)
    {
        IntPtr v = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(obj, slot))(obj, &v);
        value = hr == 0 ? v : IntPtr.Zero;
        return hr;
    }

    private static int Int(IntPtr obj, int slot, out int value)
    {
        int v = 0;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(obj, slot))(obj, &v);
        value = v;
        return hr;
    }

    private static int Long(IntPtr obj, int slot, out long value)
    {
        long v = 0;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, long*, int>)Slot(obj, slot))(obj, &v);
        value = hr == 0 ? v : 0;
        return hr;
    }

    private static bool Bool(IntPtr obj, int slot)
    {
        byte v = 0;
        return ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Slot(obj, slot))(obj, &v) == 0 && v != 0;
    }

    private static string Text(IntPtr obj, int slot)
    {
        IntPtr h = IntPtr.Zero;
        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(obj, slot))(obj, &h) != 0 || h == IntPtr.Zero) return "";
        try
        {
            var chars = WindowsGetStringRawBuffer(h, out var length);
            return chars is null ? "" : new string(chars, 0, (int)length);
        }
        finally
        {
            WindowsDeleteString(h);
        }
    }

    private static int QueryInterface(IntPtr obj, Guid iid, out IntPtr result)
    {
        IntPtr r = IntPtr.Zero;
        var hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Slot(obj, 0))(obj, &iid, &r);
        result = hr == 0 ? r : IntPtr.Zero;
        return hr;
    }

    private static void Release(IntPtr obj)
    {
        if (obj != IntPtr.Zero) Marshal.Release(obj);
    }

    [DllImport("combase.dll")] private static extern int RoInitialize(int type);
    [DllImport("combase.dll")] private static extern void RoUninitialize();
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out IntPtr hstring);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] private static extern char* WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
    [DllImport("shcore.dll")] private static extern int CreateStreamOverRandomAccessStream(IntPtr randomAccessStream, ref Guid iid, out IntPtr stream);
}

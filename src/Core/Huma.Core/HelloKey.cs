using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Huma.Core;

/// <summary>
/// A Windows Hello key of this account's (KeyCredentialManager), kept in the security chip, that
/// signs what it's given once the user shows their face, finger or PIN. Through Windows' ABI, called
/// by hand like the media sessions: the WinRT projection would bring a 25 MB library for five calls.
/// Each call runs on a thread of its own (multithreaded) and waits for the user, up to three minutes.
/// </summary>
public static unsafe class HelloKey
{
    public enum Outcome { Signed, NotFound, Cancelled, Unsupported, Failed }

    /// <summary>The key's name, this account's; Magic dungeons' only.</summary>
    public const string Name = "HUMA Desktop Environment - Magic dungeons";

    private const string ManagerClass = "Windows.Security.Credentials.KeyCredentialManager", BufferClass = "Windows.Security.Cryptography.CryptographicBuffer";
    // From Windows.winmd (10.0.26100): the interfaces' ids, and their methods' places after IInspectable's six.
    private static readonly Guid IID_ManagerStatics = new("6aac468b-0ef1-4ce0-8290-4106da6a63b5");
    private static readonly Guid IID_BufferStatics = new("320b7e22-3cb0-4cdf-8663-1d28910065eb");
    private static readonly Guid IID_AsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private const int Manager_IsSupportedAsync = 6, Manager_RequestCreateAsync = 8, Manager_OpenAsync = 9, Manager_DeleteAsync = 10;
    private const int Retrieval_Credential = 6, Retrieval_Status = 7;
    private const int Credential_RequestSignAsync = 9;
    private const int Operation_Result = 6, Operation_Status = 7;
    private const int Buffer_CreateFromByteArray = 9, Buffer_CopyToByteArray = 10;
    private const int AsyncInfo_Status = 7, AsyncInfo_Cancel = 9, AsyncOperation_GetResults = 8;

    private static readonly TimeSpan UserTime = TimeSpan.FromMinutes(3);

    /// <summary>Whether this PC and account can use Windows Hello (asks nothing of the user).</summary>
    public static bool IsSupported() => OnThread(() =>
    {
        var statics = Factory(ManagerClass, IID_ManagerStatics);
        try
        {
            if (Ptr(statics, Manager_IsSupportedAsync, out var operation) != 0) return false;
            return Await(operation, TimeSpan.FromSeconds(10), out var info) && GetBool(operation, info);
        }
        finally { Release(statics); }
    }, false);

    /// <summary>
    /// <paramref name="data"/> signed by this account's key (made first, replacing any other, when
    /// <paramref name="create"/>): Windows asks the user. Always the same signature for the same data.
    /// <paramref name="key"/>: another key's name, only for tests (never the account's real one).
    /// </summary>
    public static (Outcome Outcome, byte[]? Signature) Sign(byte[] data, bool create = false, string key = Name) => OnThread(() =>
    {
        var statics = Factory(ManagerClass, IID_ManagerStatics);
        var name = HString(key);
        nint retrieval = 0, credential = 0, buffer = 0, result = 0, signature = 0;
        try
        {
            nint operation;
            var hr = create
                ? ((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)Slot(statics, Manager_RequestCreateAsync))(statics, name, 0 /* ReplaceExisting */, &operation)
                : ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(statics, Manager_OpenAsync))(statics, name, &operation);
            if (hr != 0 || !Await(operation, UserTime, out var info) || GetPtr(operation, info, out retrieval) != 0) return (Outcome.Failed, null);
            if (Int(retrieval, Retrieval_Status) is var status and not 0) return (Of(status), null);
            if (Ptr(retrieval, Retrieval_Credential, out credential) != 0) return (Outcome.Failed, null);

            buffer = BufferOf(data);
            if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(credential, Credential_RequestSignAsync))(credential, buffer, &operation) != 0
                || !Await(operation, UserTime, out info) || GetPtr(operation, info, out result) != 0) return (Outcome.Failed, null);
            if (Int(result, Operation_Status) is var signed and not 0) return (Of(signed), null);
            if (Ptr(result, Operation_Result, out signature) != 0) return (Outcome.Failed, null);
            return BytesOf(signature) is { } bytes ? (Outcome.Signed, bytes) : (Outcome.Failed, null);
        }
        finally
        {
            foreach (var obj in new[] { statics, retrieval, credential, buffer, result, signature }) Release(obj);
            WindowsDeleteString(name);
        }
    }, (Outcome.Failed, null));

    /// <summary>The key gone from this account.</summary>
    public static void Delete() => OnThread(() =>
    {
        var statics = Factory(ManagerClass, IID_ManagerStatics);
        var name = HString(Name);
        try
        {
            nint action;
            if (((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(statics, Manager_DeleteAsync))(statics, name, &action) == 0 && Await(action, TimeSpan.FromSeconds(10), out var info))
            {
                Release(info);
                Release(action);
            }
            return true;
        }
        finally
        {
            Release(statics);
            WindowsDeleteString(name);
        }
    }, false);

    /// <summary>KeyCredentialStatus: 2 not found, 3 cancelled, 4 the user prefers a password, 6 the chip locked.</summary>
    private static Outcome Of(int status) => status switch { 2 => Outcome.NotFound, 3 or 4 => Outcome.Cancelled, 6 => Outcome.Unsupported, _ => Outcome.Failed };

    private static T OnThread<T>(Func<T> work, T failed)
    {
        var result = failed;
        var thread = new Thread(() =>
        {
            RoInitialize(1); // multithreaded
            try { result = work(); }
            catch (Exception ex) when (ex is COMException or InvalidOperationException) { Log.Error("Windows Hello failed", ex); }
            finally { RoUninitialize(); }
        }) { IsBackground = true, Name = "HUMA Windows Hello" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        thread.Join();
        return result;
    }

    private static nint Factory(string className, Guid iid)
    {
        var name = HString(className);
        try
        {
            var hr = RoGetActivationFactory(name, ref iid, out var factory);
            if (hr != 0) throw new COMException("No " + className, hr);
            return factory;
        }
        finally { WindowsDeleteString(name); }
    }

    private static nint BufferOf(byte[] data)
    {
        var statics = Factory(BufferClass, IID_BufferStatics);
        try
        {
            nint buffer;
            fixed (byte* bytes = data)
                if (((delegate* unmanaged[Stdcall]<nint, uint, byte*, nint*, int>)Slot(statics, Buffer_CreateFromByteArray))(statics, (uint)data.Length, bytes, &buffer) != 0)
                    throw new COMException("No buffer");
            return buffer;
        }
        finally { Release(statics); }
    }

    private static byte[]? BytesOf(nint buffer)
    {
        var statics = Factory(BufferClass, IID_BufferStatics);
        try
        {
            uint length;
            byte* bytes;
            if (((delegate* unmanaged[Stdcall]<nint, nint, uint*, byte**, int>)Slot(statics, Buffer_CopyToByteArray))(statics, buffer, &length, &bytes) != 0) return null;
            try { return new ReadOnlySpan<byte>(bytes, (int)length).ToArray(); }
            finally { Marshal.FreeCoTaskMem((nint)bytes); }
        }
        finally { Release(statics); }
    }

    /// <summary>Waits for an operation to finish; its IAsyncInfo (to release) when it did, false when it failed, was cancelled or took too long.</summary>
    private static bool Await(nint operation, TimeSpan most, out nint info)
    {
        info = 0;
        if (operation == 0) return false;
        var iid = IID_AsyncInfo;
        nint found;
        if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(operation, 0))(operation, &iid, &found) != 0)
        {
            Release(operation);
            return false;
        }
        for (var clock = Stopwatch.StartNew(); ; Thread.Sleep(20))
        {
            var status = Int(found, AsyncInfo_Status);
            if (status == 1)
            {
                info = found;
                return true; // completed: the caller takes the results, then releases both
            }
            if (status != 0 || clock.Elapsed > most)
            {
                if (status == 0) ((delegate* unmanaged[Stdcall]<nint, int>)Slot(found, AsyncInfo_Cancel))(found);
                Release(found);
                Release(operation);
                return false;
            }
        }
    }

    private static int GetPtr(nint operation, nint info, out nint value)
    {
        var hr = Ptr(operation, AsyncOperation_GetResults, out value);
        Release(info);
        Release(operation);
        return hr;
    }

    private static bool GetBool(nint operation, nint info)
    {
        byte value = 0;
        var hr = ((delegate* unmanaged[Stdcall]<nint, byte*, int>)Slot(operation, AsyncOperation_GetResults))(operation, &value);
        Release(info);
        Release(operation);
        return hr == 0 && value != 0;
    }

    private static void* Slot(nint obj, int slot) => (*(void***)obj)[slot];

    private static int Ptr(nint obj, int slot, out nint value)
    {
        nint v = 0;
        var hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(obj, slot))(obj, &v);
        value = hr == 0 ? v : 0;
        return hr;
    }

    private static int Int(nint obj, int slot)
    {
        int v = -1;
        return ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(obj, slot))(obj, &v) == 0 ? v : -1;
    }

    private static nint HString(string text) => WindowsCreateString(text, text.Length, out var h) == 0 ? h : throw new COMException("No string");

    private static void Release(nint obj)
    {
        if (obj != 0) Marshal.Release(obj);
    }

    [DllImport("combase.dll")] private static extern int RoInitialize(int type);
    [DllImport("combase.dll")] private static extern void RoUninitialize();
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out nint hstring);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint hstring);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint classId, ref Guid iid, out nint factory);
}

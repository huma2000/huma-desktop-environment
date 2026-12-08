using System.Runtime.CompilerServices;
using Jardines.Services;

// Loc keeps the interface language in a static field; tests that switch it must not overlap.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Jardines.Tests;

internal static class TestSetup
{
    /// <summary>
    /// English texts for every test, whatever the language of the machine running them; and errors
    /// the tests provoke on purpose go to a log of their own, not the user's log, and nothing goes into %APPDATA%\HUMA.
    /// </summary>
    [ModuleInitializer]
    internal static void Prepare()
    {
        Loc.SetLanguage("en");
        HumaPaths.DataFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "huma-tests");
        Log.LogPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jardines-tests.log");
    }
}

/// <summary>A folder under %TEMP% that is deleted after the test.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jardines-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name, int bytes = 0, DateTime? modified = null)
    {
        var path = System.IO.Path.Combine(Path, name);
        System.IO.File.WriteAllBytes(path, new byte[bytes]);
        if (modified is { } m) System.IO.File.SetLastWriteTime(path, m);
        return path;
    }

    public string Folder(string name, DateTime? modified = null)
    {
        var path = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(path);
        if (modified is { } m) Directory.SetLastWriteTime(path, m);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch (IOException) { /* best effort */ }
    }
}

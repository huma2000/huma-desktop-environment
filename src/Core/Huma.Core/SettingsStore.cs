namespace Huma.Core;

/// <summary>
/// A module's settings file, which can be read ahead on another thread while HDE gets ready
/// (<see cref="IHumaModule.Prepare"/>): the first read of each kind of settings takes a good part of
/// a module's start, as .NET works out how to read it.
/// </summary>
public abstract class SettingsStore<T> where T : class
{
    private T? _ahead;

    /// <summary>Reads the settings now; the next <see cref="Load"/> gives these.</summary>
    public void ReadAhead() => Interlocked.Exchange(ref _ahead, Read());

    /// <summary>The settings as they were read ahead (once), else from the file.</summary>
    public T Load() => Interlocked.Exchange(ref _ahead, null) ?? Read();

    /// <summary>From the file; never fails (the defaults, if it can't be read).</summary>
    protected abstract T Read();
}

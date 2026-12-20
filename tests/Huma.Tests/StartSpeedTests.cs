using Huma.Core;

namespace Huma.Tests;

/// <summary>What makes HDE start faster: settings read ahead, one window for every shortcut.</summary>
public class StartSpeedTests
{
    private sealed class Box { public int Read; }

    private sealed class Store : SettingsStore<Box>
    {
        public int Reads;
        protected override Box Read() => new() { Read = ++Reads };
    }

    [Fact]
    public void SettingsReadAhead_AreGivenOnce_ThenReadAgain()
    {
        var store = new Store();
        store.ReadAhead();
        Assert.Equal(1, store.Load().Read);
        Assert.Equal(1, store.Reads);
        Assert.Equal(2, store.Load().Read); // later: what the file has then
    }

    [Fact]
    public void Settings_NotReadAhead_AreRead() => Assert.Equal(1, new Store().Load().Read);

    [Fact]
    public void Shortcuts_ShareAWindow_AndGoOneByOne() => OnSta(() =>
    {
        // Keys no keyboard has, so nobody's shortcuts are taken meanwhile.
        using var first = new GlobalHotkey("Ctrl+Alt+Shift+F23", () => { }, "a test");
        var second = new GlobalHotkey("Ctrl+Alt+Shift+F24", () => { }, "a test");
        Assert.True(first.Working && second.Working);
        using (var taken = new GlobalHotkey("Ctrl+Alt+Shift+F24", () => { }, "a test")) Assert.False(taken.Working);
        Assert.True(second.Working); // one that never worked took nothing with it
        second.Dispose();
        second.Dispose();
        using var again = new GlobalHotkey("Ctrl+Alt+Shift+F24", () => { }, "a test");
        Assert.True(again.Working);
    });

    private static void OnSta(Action work)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try { work(); }
            catch (Exception ex) { failed = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed is not null) throw new Xunit.Sdk.XunitException(failed.ToString());
    }
}

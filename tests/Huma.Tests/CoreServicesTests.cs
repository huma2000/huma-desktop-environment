using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Interop;

namespace Huma.Tests;

/// <summary>v0.20: services in the core that the modules share: the window list and actions.</summary>
public class CoreServicesTests
{
    private const long ToolWindow = 0x80, AppWindow = 0x40000, NoActivate = 0x08000000;

    [Fact]
    public void The_window_list_follows_the_taskbar_rule()
    {
        Assert.True(WindowTracker.IsListed(0, owned: false, cloaked: 0, onCurrentDesktop: true));
        Assert.False(WindowTracker.IsListed(ToolWindow, owned: false, cloaked: 0, onCurrentDesktop: true));
        Assert.False(WindowTracker.IsListed(NoActivate, owned: false, cloaked: 0, onCurrentDesktop: true));
        Assert.False(WindowTracker.IsListed(0, owned: true, cloaked: 0, onCurrentDesktop: true)); // a dialog
        Assert.True(WindowTracker.IsListed(AppWindow | ToolWindow, owned: true, cloaked: 0, onCurrentDesktop: true));

        // Cloaked: only windows the shell hides because they're on another virtual desktop.
        Assert.True(WindowTracker.IsListed(0, owned: false, cloaked: WindowTracker.DWM_CLOAKED_SHELL, onCurrentDesktop: false));
        Assert.False(WindowTracker.IsListed(0, owned: false, cloaked: WindowTracker.DWM_CLOAKED_SHELL, onCurrentDesktop: true));
        Assert.False(WindowTracker.IsListed(0, owned: false, cloaked: WindowTracker.DWM_CLOAKED_SHELL, onCurrentDesktop: null));
        Assert.False(WindowTracker.IsListed(0, owned: false, cloaked: 1, onCurrentDesktop: false)); // the app hid it
    }

    [Fact]
    public void The_window_list_sees_a_window_open_and_close()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var tracker = new WindowTracker();
                // Far off screen and never activated: nothing shows and the window in front stays in front.
                var window = new Window
                {
                    Title = "HUMA window list test", Width = 200, Height = 100, Left = -32000, Top = -32000,
                    ShowActivated = false, ShowInTaskbar = true, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                var handle = new WindowInteropHelper(window).Handle;
                tracker.Refresh();
                var seen = Assert.Single(tracker.Windows, w => w.Handle == handle);
                Assert.Equal("HUMA window list test", seen.Title);
                Assert.Equal(Environment.ProcessId, seen.ProcessId);
                Assert.Equal(Environment.ProcessPath, seen.ProgramPath, StringComparer.OrdinalIgnoreCase);

                window.Close();
                tracker.Refresh();
                Assert.DoesNotContain(tracker.Windows, w => w.Handle == handle);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    [Fact]
    public void Keys_are_read_by_name_and_pressed_in_order()
    {
        Assert.Equal(new ushort[] { 0x11, 0x10, 0x1B }, HumaActions.ParseKeys("Ctrl+Shift+Esc"));
        Assert.Equal(new ushort[] { 0x5B, 'D' }, HumaActions.ParseKeys("win + d"));
        Assert.Equal(new ushort[] { 0x12, 0x73 }, HumaActions.ParseKeys("Alt+F4"));
        Assert.Equal(new ushort[] { 0x7B }, HumaActions.ParseKeys("F12"));
        Assert.Equal(new ushort[] { 0xB3 }, HumaActions.ParseKeys("MediaPlayPause"));
        Assert.Null(HumaActions.ParseKeys("Ctrl+Banana"));
        Assert.Null(HumaActions.ParseKeys("F25"));
        Assert.Null(HumaActions.ParseKeys(" + "));
    }

    [Fact]
    public void Key_presses_are_the_size_Windows_expects()
    {
        // SendInput refuses the whole batch if INPUT's size is wrong: 40 bytes in a 64-bit process.
        var input = typeof(HumaActions).GetNestedType("Input", BindingFlags.NonPublic)!;
        Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf(input));
    }

    [Fact]
    public void Modules_offer_commands_that_actions_run()
    {
        var ran = 0;
        HumaActions.Register("test.Hello", () => "Say hello", () => ran++);
        try
        {
            var action = new HumaAction { Kind = HumaActionKind.Command, Target = "TEST.hello" };
            Assert.Contains(("test.Hello", "Say hello"), HumaActions.Commands);
            Assert.Equal("Say hello", HumaActions.Describe(action));
            Assert.True(HumaActions.Run(action));
            Assert.Equal(1, ran);

            HumaActions.Unregister("test.");
            Assert.False(HumaActions.Run(action)); // its module stopped: nothing runs, nothing breaks
            Assert.Equal(1, ran);
            Assert.Equal("TEST.hello", HumaActions.Describe(action));
        }
        finally
        {
            HumaActions.Unregister("test.");
        }
    }

    [Fact]
    public void Actions_have_names_and_keep_in_settings_files()
    {
        Assert.Equal("notepad", HumaActions.Describe(new HumaAction { Kind = HumaActionKind.Run, Target = @"C:\Windows\notepad.exe" }));
        Assert.Equal("Downloads", HumaActions.Describe(new HumaAction { Kind = HumaActionKind.Open, Target = @"C:\Users\me\Downloads\" }));
        Assert.Equal("Mine", HumaActions.Describe(new HumaAction { Kind = HumaActionKind.Keys, Target = "Win+D", Title = "Mine" }));

        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var action = new HumaAction { Kind = HumaActionKind.Run, Target = "app.exe", Arguments = "--fast", WorkingFolder = @"C:\Work" };
        var json = JsonSerializer.Serialize(action, options);
        Assert.Contains("\"Run\"", json);
        Assert.Equal(action, JsonSerializer.Deserialize<HumaAction>(json, options));
    }
}

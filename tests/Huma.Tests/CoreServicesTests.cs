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

    /// <summary>Win+Shift+arrow and snapping by keys move a window without a drag: the docks of both screens must know.</summary>
    [Fact]
    public void A_window_moved_to_another_screen_without_dragging_is_seen_only_when_followed()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var tracker = new WindowTracker();
                // Two screens side by side, as far as the tracker knows, both far off the real one.
                tracker.MonitorOf = h => { Huma.Core.Native.NativeMethods.GetWindowRect(h, out var r); return r.Left < -25000 ? 1 : 2; };
                var window = new Window
                {
                    Title = "HUMA screens test", Width = 200, Height = 100, Left = -32000, Top = -32000,
                    ShowActivated = false, ShowInTaskbar = true, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                var handle = new WindowInteropHelper(window).Handle;
                tracker.Refresh();
                IntPtr Screen() => tracker.Windows.Single(w => w.Handle == handle).Monitor;
                void Move(int x)
                {
                    Huma.Core.Native.NativeMethods.SetWindowPos(handle, 0, x, -32000, 0, 0, 0x0001 | 0x0004 | 0x0010); // no size, order or focus
                    var frame = new System.Windows.Threading.DispatcherFrame();
                    var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                    wait.Tick += (_, _) => { wait.Stop(); frame.Continue = false; };
                    wait.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                }
                Assert.Equal(1, Screen());
                var changes = 0;
                tracker.Changed += w => { if (w.Handle == handle) changes++; };
                Assert.Equal(0, tracker.MovesFollowed);
                tracker.FollowScreens = true; // it isn't the window in front: every listed one is followed
                Assert.InRange(tracker.MovesFollowed, 1, tracker.Windows.Count);
                Move(-31000);
                Assert.Equal((1, 0), ((int)Screen(), changes)); // the same screen: nothing to say
                Move(-20000);
                Assert.Equal((2, 1), ((int)Screen(), changes));
                tracker.FollowScreens = false;
                Move(-32000);
                Assert.Equal((2, 0), ((int)Screen(), tracker.MovesFollowed));

                // A window that opens while they're followed is too.
                window.Close();
                tracker.Refresh();
                tracker.FollowScreens = true;
                window = new Window
                {
                    Title = "HUMA screens test", Width = 200, Height = 100, Left = -32000, Top = -32000,
                    ShowActivated = false, ShowInTaskbar = true, WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                handle = new WindowInteropHelper(window).Handle;
                tracker.Refresh();
                Assert.Equal(1, (int)Screen());
                Move(-20000);
                Assert.Equal(2, (int)Screen());
                window.Close();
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
    public void Keys_recorded_in_the_action_editor_read_back_as_the_same_keys()
    {
        var keys = new[]
        {
            System.Windows.Input.Key.A, System.Windows.Input.Key.D7, System.Windows.Input.Key.NumPad3, System.Windows.Input.Key.F11,
            System.Windows.Input.Key.Escape, System.Windows.Input.Key.Return, System.Windows.Input.Key.PageDown,
            System.Windows.Input.Key.Left, System.Windows.Input.Key.Delete, System.Windows.Input.Key.MediaPlayPause,
        };
        foreach (var key in keys)
        {
            var name = ActionEditor.KeyName(key);
            Assert.NotNull(name);
            Assert.NotNull(HumaActions.ParseKeys("Ctrl+" + name));
        }
        Assert.Null(ActionEditor.KeyName(System.Windows.Input.Key.Oem3)); // not one an action can press
        Assert.Equal(new ushort[] { 0x11, 0x22 }, HumaActions.ParseKeys("Ctrl+" + ActionEditor.KeyName(System.Windows.Input.Key.PageDown)));
    }

    [Fact]
    public void The_action_editor_shows_what_each_kind_of_action_needs()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var make = typeof(ActionEditor).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, new[] { typeof(HumaAction) })!;
                var editor = (ActionEditor)make.Invoke(new object?[] { new HumaAction { Kind = HumaActionKind.Run, Target = "cmd.exe", Arguments = "/k" } });
                Visibility Row(string field) =>
                    ((FrameworkElement)typeof(ActionEditor).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)!).Visibility;
                Assert.Equal((Visibility.Visible, Visibility.Visible, Visibility.Collapsed), (Row("_targetRow"), Row("_argumentsRow"), Row("_keysRow")));

                var kind = (System.Windows.Controls.ComboBox)typeof(ActionEditor).GetField("_kind", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(editor)!;
                kind.SelectedIndex = 2; // press keys
                Assert.Equal((Visibility.Collapsed, Visibility.Collapsed, Visibility.Visible), (Row("_targetRow"), Row("_argumentsRow"), Row("_keysRow")));
                editor.Close();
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

    [Fact]
    public void Programs_without_an_app_id_get_the_one_windows_makes_from_their_path()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        Assert.Equal(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\notepad.exe",
            Huma.Core.Native.JumpLists.ImplicitAppId(Path.Combine(system, "notepad.exe")), ignoreCase: true);
        Assert.Equal(@"Z:\Tools\tool.exe", Huma.Core.Native.JumpLists.ImplicitAppId(@"Z:\Tools\tool.exe")); // in no known folder
        Assert.Null(Huma.Core.Native.JumpLists.ImplicitAppId(null));
    }

    /// <summary>What Shell_NotifyIcon sends the tray: the signature, the call, then NOTIFYICONDATA with 32-bit handles.</summary>
    private static byte[] NotifyCall(uint call, int window, uint id, uint flags, string tip, uint version = 0, Guid guid = default)
    {
        var data = new byte[8 + 956];
        BitConverter.GetBytes(Huma.Core.Native.TrayService.Signature).CopyTo(data, 0);
        BitConverter.GetBytes(call).CopyTo(data, 4);
        BitConverter.GetBytes(956).CopyTo(data, 8);
        BitConverter.GetBytes(window).CopyTo(data, 12);
        BitConverter.GetBytes(id).CopyTo(data, 16);
        BitConverter.GetBytes(flags).CopyTo(data, 20);
        BitConverter.GetBytes(0x8001u).CopyTo(data, 24);
        BitConverter.GetBytes(0x10033).CopyTo(data, 28);
        System.Text.Encoding.Unicode.GetBytes(tip).CopyTo(data, 32);
        BitConverter.GetBytes(1u).CopyTo(data, 288); // state: hidden
        BitConverter.GetBytes(1u).CopyTo(data, 292); // mask: hidden
        BitConverter.GetBytes(version).CopyTo(data, 808);
        guid.ToByteArray().CopyTo(data, 944);
        return data;
    }

    [Fact]
    public void Tray_calls_are_read_as_programs_send_them()
    {
        var guid = Guid.NewGuid();
        var call = Huma.Core.Native.TrayService.ReadNotify(NotifyCall(1, 0x560F04, 7, 0x2F, "Downloads: 3", 4, guid))!;
        Assert.Equal(1u, call.Message);
        Assert.Equal((IntPtr)0x560F04, call.Window);
        Assert.Equal(7u, call.Id);
        Assert.Equal(0x2Fu, call.Flags);
        Assert.Equal(0x8001u, call.CallbackMessage);
        Assert.Equal((IntPtr)0x10033, call.Icon);
        Assert.Equal("Downloads: 3", call.Tip);
        Assert.Equal((1u, 1u), (call.State, call.StateMask));
        Assert.Equal(4u, call.Version);
        Assert.Equal(guid, call.Guid);

        var wrong = NotifyCall(0, 1, 1, 0, "");
        wrong[0] = 0;
        Assert.Null(Huma.Core.Native.TrayService.ReadNotify(wrong)); // not the tray's data
        Assert.Null(Huma.Core.Native.TrayService.ReadNotify(new byte[4]));
    }

    [Fact]
    public void Balloons_are_read_with_their_title_text_and_flags()
    {
        var data = NotifyCall(1, 0x1234, 3, 0x10 /* NIF_INFO */, "tip", 4);
        System.Text.Encoding.Unicode.GetBytes("Backup finished").CopyTo(data, 8 + 288);
        System.Text.Encoding.Unicode.GetBytes("Sync").CopyTo(data, 8 + 804);
        BitConverter.GetBytes(1u).CopyTo(data, 8 + 932); // NIIF_INFO
        var call = Huma.Core.Native.TrayService.ReadNotify(data)!;
        Assert.Equal(("Backup finished", "Sync", 1u), (call.Info, call.InfoTitle, call.InfoFlags));
        Assert.Equal(4u, call.Version); // the balloon's fields leave the version where it was
        Assert.Equal("tip", call.Tip);

        var plain = Huma.Core.Native.TrayService.ReadNotify(NotifyCall(1, 0x1234, 3, 0x2, "tip"))!;
        Assert.Equal(("", ""), (plain.Info, plain.InfoTitle));
    }

    [Fact]
    public void Icon_place_questions_are_read_and_clicks_packed_per_version()
    {
        var question = new byte[40];
        BitConverter.GetBytes(Huma.Core.Native.TrayService.Signature).CopyTo(question, 0);
        BitConverter.GetBytes(2u).CopyTo(question, 4);
        BitConverter.GetBytes(0x1234).CopyTo(question, 16);
        BitConverter.GetBytes(9u).CopyTo(question, 20);
        var asked = Huma.Core.Native.TrayService.ReadIdentifier(question)!;
        Assert.Equal((2u, (IntPtr)0x1234, 9u, Guid.Empty), (asked.Message, asked.Window, asked.Id, asked.Guid));

        var icon = new Huma.Core.Native.NotificationIcon { Key = "k", Identity = "i", Id = 9, Version = 4 };
        // Version 4: the place in wParam, the event and the icon's number in lParam.
        Assert.Equal(((IntPtr)((200 << 16) | 100), (IntPtr)((9 << 16) | 0x202)), Huma.Core.Native.TrayService.Packed(icon, 0x202, 100, 200));
        // Older: the number in wParam, the event in lParam.
        Assert.Equal(((IntPtr)9, (IntPtr)0x202), Huma.Core.Native.TrayService.Packed(icon with { Version = 0 }, 0x202, 100, 200));
    }

    [Fact]
    public void Other_programs_icons_are_copied_only_if_they_are_icons_and_never_large()
    {
        // A 256-pixel icon is copied at most 64 pixels a side.
        var big = CreateIconBig(256);
        try
        {
            var image = (System.Windows.Media.Imaging.BitmapSource)Huma.Core.Native.IconImages.FromHandle(big, 64)!;
            Assert.True(image.IsFrozen);
            Assert.Equal((64, 64), (image.PixelWidth, image.PixelHeight));
            image = (System.Windows.Media.Imaging.BitmapSource)Huma.Core.Native.IconImages.FromHandle(big, 512)!;
            Assert.Equal(256, image.PixelWidth); // small enough: as it is
        }
        finally
        {
            DestroyIcon(big);
        }
        // A handle that isn't an icon (a window, a made-up number) gives nothing.
        Assert.Null(Huma.Core.Native.IconImages.FromHandle(IntPtr.Zero));
        Assert.Null(Huma.Core.Native.IconImages.FromHandle((IntPtr)0x1234567));
    }

    private static IntPtr CreateIconBig(int size)
    {
        var and = new byte[size * size / 8];
        var xor = new byte[size * size * 4];
        var icon = CreateIcon(IntPtr.Zero, size, size, 1, 32, and, xor);
        Assert.NotEqual(IntPtr.Zero, icon);
        return icon;
    }

    [DllImport("user32.dll")] private static extern IntPtr CreateIcon(IntPtr instance, int width, int height, byte planes, byte bits, byte[] and, byte[] xor);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}

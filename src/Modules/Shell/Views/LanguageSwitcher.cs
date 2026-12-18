using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shell.Views;

/// <summary>
/// The input language switcher (v0.36), Explorer's Win+Space when it isn't there: the keyboard
/// languages installed, the one the window in front uses marked. Each Win+Space (Shift: back) moves
/// along while the Windows key is held; letting go of it switches the window in front to the one
/// chosen. Also a command (for a dock button or the magic wheel): the next language, at once.
/// </summary>
public sealed class LanguageSwitcher : Window
{
    private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C, WM_INPUTLANGCHANGEREQUEST = 0x0050;

    private static LanguageSwitcher? _open;
    private readonly List<(IntPtr Layout, string Name)> _layouts;
    private readonly IntPtr _target;
    private readonly StackPanel _list = new();
    private readonly DispatcherTimer _watch;
    private int _selected;

    /// <summary>Win+Space (step 1) or Shift+Win+Space (step -1): opens the switcher, or moves along in it.</summary>
    public static void Step(int step)
    {
        if (_open is { } open)
        {
            open.Select(Wrap(open._selected + step, open._layouts.Count));
            return;
        }
        var target = GetForegroundWindow();
        var layouts = Layouts();
        if (layouts.Count < 2) return; // nothing to switch to
        var current = layouts.FindIndex(l => l.Layout == LayoutOf(target));
        _open = new LanguageSwitcher(layouts, target);
        _open.Show();
        _open.Select(Wrap(Math.Max(current, 0) + step, layouts.Count));
    }

    /// <summary>The next language for the window in front, without showing the list (the command).</summary>
    public static void Next()
    {
        var target = GetForegroundWindow();
        var layouts = Layouts();
        if (layouts.Count < 2) return;
        var current = layouts.FindIndex(l => l.Layout == LayoutOf(target));
        var next = layouts[Wrap(Math.Max(current, 0) + 1, layouts.Count)];
        Apply(target, next.Layout);
        KeyOverlay.ShowLanguage(next.Name);
    }

    public static void CloseNow() => _open?.Close();

    /// <summary>One along, round at either end.</summary>
    public static int Wrap(int index, int count) => count <= 0 ? 0 : ((index % count) + count) % count;

    /// <summary>The keyboard languages installed, in Windows' order, each named by its language (numbered when two share one).</summary>
    public static List<(IntPtr Layout, string Name)> Layouts()
    {
        var count = GetKeyboardLayoutList(0, null);
        var handles = new IntPtr[Math.Max(count, 0)];
        if (count > 0) GetKeyboardLayoutList(count, handles);
        return Name(handles);
    }

    /// <summary>Names for the layouts: the language's own name, with a number when the same language has more than one.</summary>
    public static new List<(IntPtr Layout, string Name)> Name(IReadOnlyList<IntPtr> layouts)
    {
        var names = layouts.Select(l => LanguageName((int)(l.ToInt64() & 0xFFFF))).ToList();
        var result = new List<(IntPtr, string)>();
        for (var i = 0; i < layouts.Count; i++)
        {
            var same = names.Count(n => n == names[i]);
            var nth = names.Take(i + 1).Count(n => n == names[i]);
            result.Add((layouts[i], same > 1 ? $"{names[i]} ({nth})" : names[i]));
        }
        return result;
    }

    /// <summary>A language ID's name in that language ("español (España)"); its number if Windows doesn't know it.</summary>
    public static string LanguageName(int languageId)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(languageId);
            var name = culture.NativeName;
            return name.Length > 0 ? char.ToUpper(name[0], culture) + name[1..] : culture.Name;
        }
        catch (CultureNotFoundException)
        {
            return $"0x{languageId:X4}";
        }
    }

    private static IntPtr LayoutOf(IntPtr hwnd) => GetKeyboardLayout(GetWindowThreadProcessId(hwnd, out _));

    /// <summary>Asks the window to take the language (as Windows' own switcher does); HDE's own windows take it too.</summary>
    private static void Apply(IntPtr target, IntPtr layout)
    {
        if (target != IntPtr.Zero) PostMessage(target, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, layout);
        ActivateKeyboardLayout(layout, 0);
    }

    private LanguageSwitcher(List<(IntPtr Layout, string Name)> layouts, IntPtr target)
    {
        _layouts = layouts;
        _target = target;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = Loc.Get("ShellLanguageTitle");
        var text = TryFindResource("Huma.MenuForeground") as Brush ?? Brushes.White;
        _list.Children.Add(new TextBlock { Text = Loc.Get("ShellLanguageTitle"), Foreground = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 8, 8) });
        foreach (var (_, name) in layouts)
            _list.Children.Add(new Border
            {
                Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 1, 0, 1), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent,
                CornerRadius = new CornerRadius(Theme.Corners.Small + 2), MinWidth = 220,
                Child = new TextBlock { Text = name, Foreground = text },
            });
        var panel = new Border { Padding = new Thickness(10), BorderThickness = new Thickness(1), Child = _list };
        panel.SetResourceReference(Border.BackgroundProperty, "Huma.MenuBackground");
        panel.SetResourceReference(Border.BorderBrushProperty, "Huma.MenuBorder");
        panel.SetResourceReference(Border.CornerRadiusProperty, "Huma.CornerMenu");
        Content = panel;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(handle, -20, new IntPtr(GetWindowLongPtr(handle, -20).ToInt64() | 0x08000000 | 0x80)); // never activated, not in Alt+Tab
        };
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - ActualWidth) / 2;
            Top = area.Top + (area.Height - ActualHeight) / 2;
        };
        // The Windows key let go: the choice is made.
        _watch = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, (_, _) =>
        {
            if ((GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0) return;
            var chosen = _layouts[_selected].Layout;
            Close();
            Apply(_target, chosen);
        }, Dispatcher);
        _watch.Start();
        Closed += (_, _) =>
        {
            _watch.Stop();
            if (_open == this) _open = null;
        };
    }

    private void Select(int index)
    {
        _selected = Math.Clamp(index, 0, _layouts.Count - 1);
        var accent = TryFindResource("Huma.Accent") as Brush ?? Brushes.DodgerBlue;
        var hover = TryFindResource("Huma.MenuHighlight") as Brush ?? Brushes.DimGray;
        for (var i = 0; i < _layouts.Count; i++)
        {
            var row = (Border)_list.Children[i + 1];
            row.BorderBrush = i == _selected ? accent : Brushes.Transparent;
            row.Background = i == _selected ? hover : Brushes.Transparent;
        }
        System.Windows.Automation.AutomationProperties.SetName(this, _layouts[_selected].Name);
    }

    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[]? list);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern IntPtr ActivateKeyboardLayout(IntPtr layout, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
}

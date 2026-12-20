using System.Windows;
using System.Windows.Controls;

namespace Huma.Core.Widgets;

/// <summary>
/// A note: written in its flyout (which takes the keyboard while open), kept as typed. On a dock
/// it's a symbol with the note as its tooltip; on the desktop or in a garden the note shows itself.
/// </summary>
internal sealed class NoteWidget : Widget
{
    private readonly TextBlock? _text;

    public NoteWidget(WidgetSettings settings, WidgetLook look) : base(settings, look)
    {
        if (look.Size >= 64)
        {
            _text = new TextBlock
            {
                Foreground = look.Text, FontSize = Math.Max(11, Math.Round(look.Size * 0.18)), TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = look.Size * 3, MaxHeight = look.Size * 2.2, Margin = new Thickness(6, 4, 6, 4),
            };
            SetFace(_text);
        }
        else SetFace(FaceGlyph(""));
    }

    protected override bool FlyoutTakesKeyboard => true;

    protected override void Update()
    {
        var note = Settings.Text ?? "";
        ToolTip = note.Length == 0 ? Loc.Get("WidgetNoteEmpty") : Shorten(note, 400);
        if (_text is null) return;
        _text.Text = note.Length == 0 ? Loc.Get("WidgetNoteEmpty") : note;
        _text.Opacity = note.Length == 0 ? 0.6 : 1;
    }

    internal static string Shorten(string text, int most) => text.Length <= most ? text : text[..most].TrimEnd() + "…";

    private const string StickyNotes = "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe";

    /// <summary>Windows' own notes; Notepad if they aren't there.</summary>
    protected override Action? Program => () => Open(System.IO.Directory.Exists(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", StickyNotes))
        ? $"{Huma.Core.Native.InstalledApps.AppsFolder}\\{StickyNotes}!App" : "notepad.exe");

    public override void AddOptions(ItemsControl menu)
    {
        if (!string.IsNullOrEmpty(Settings.Text))
            menu.Items.Add(Entry(Loc.Get("WidgetNoteClear"), () =>
            {
                if (!ConfirmDialog.Ask(Loc.Get("WidgetNoteClear"), Loc.Get("WidgetNoteClearAsk"))) return;
                Settings.Text = null;
                Keep();
                Update();
            }));
    }

    protected override FrameworkElement Details()
    {
        var box = new TextBox
        {
            Text = Settings.Text ?? "", AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
            Width = 320, Height = 240, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(6),
        };
        box.TextChanged += (_, _) =>
        {
            Settings.Text = box.Text.Length == 0 ? null : box.Text;
            Update();
        };
        box.Loaded += (_, _) =>
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
        };
        // Kept when the flyout goes, not at every key.
        box.Unloaded += (_, _) => Keep();
        var panel = new StackPanel();
        panel.Children.Add(Line(Loc.Get("WidgetNote"), 0.7));
        panel.Children.Add(box);
        return panel;
    }
}

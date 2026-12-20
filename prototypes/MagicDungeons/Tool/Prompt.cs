using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dungeons;

internal static class Prompt
{
    /// <summary>The key, or null if the user gave up. In tests (DUNGEON_ANSWERS) the answers are a file's lines, one each time.</summary>
    public static RSA? Ask(Vault vault, string program)
    {
        Runner.Note("asked");
        if (Environment.GetEnvironmentVariable("DUNGEON_ANSWERS") is { } answers)
        {
            var lines = File.ReadAllLines(answers);
            if (lines.Length == 0) return null;
            File.WriteAllLines(answers, lines[1..]);
            return vault.Open(lines[0], Vault.Password);
        }
        RSA? key = null;
        var thread = new Thread(() => key = Show(vault, program));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return key;
    }

    private static RSA? Show(Vault vault, string program)
    {
        RSA? key = null;
        var tries = 0;
        var said = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick, Margin = new Thickness(0, 8, 0, 0) };
        var box = new PasswordBox { Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(4) };
        var open = new Button { Content = "Open", IsDefault = true, MinWidth = 90, Padding = new Thickness(8, 4, 8, 4) };
        var hello = new Button { Content = "Windows Hello", MinWidth = 110, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(8, 0, 0, 0), Visibility = Hello.Salt(vault) is null ? Visibility.Collapsed : Visibility.Visible };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        var window = new Window
        {
            Title = "Magic dungeons (prototype)", Width = 400, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Topmost = true,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Children =
                {
                    new TextBlock { Text = Path.GetFileNameWithoutExtension(program) + " is locked", FontSize = 18, FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = program, Opacity = 0.6, TextTrimming = TextTrimming.CharacterEllipsis },
                    box, said,
                    new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0), Children = { open, hello, cancel } },
                },
            },
        };
        open.Click += async (_, _) =>
        {
            open.IsEnabled = false;
            var given = box.Password;
            box.Clear();
            key = await Task.Run(() => vault.Open(given, Vault.Password));
            if (key is not null)
            {
                window.Close();
                return;
            }
            said.Text = "That isn't the password.";
            await Task.Delay(Math.Min(30, 1 << Math.Min(tries++, 5)) * 1000);
            open.IsEnabled = true;
            box.Focus();
        };
        hello.Click += async (_, _) =>
        {
            key = await Hello.Open(vault);
            if (key is not null) window.Close();
            else said.Text = "Windows Hello didn't open it.";
        };
        window.Loaded += (_, _) =>
        {
            window.Activate();
            box.Focus();
        };
        window.ShowDialog();
        return key;
    }
}

using Huma.Core.Native;

namespace Shell.Tests;

/// <summary>v0.34: Windows' notifications shown by HDE without Explorer.</summary>
public class NotificationTests
{
    private const string Generic = """
        <toast launch="action=open&amp;id=7" scenario="reminder">
          <visual>
            <binding template="ToastGeneric">
              <text>Meeting</text>
              <text>In 5 minutes</text>
              <text>Room 2</text>
              <text placement="attribution">Calendar</text>
              <image placement="appLogoOverride" src="https://example.com/a.png"/>
            </binding>
          </visual>
          <actions>
            <input id="reply" type="text" placeHolderContent="Reply"/>
            <input id="when" type="selection"><selection id="5" content="5 minutes"/><selection id="15" content="15 minutes"/></input>
            <action content="Send" arguments="send" hint-inputId="reply"/>
            <action content="Open site" arguments="https://example.com/" activationType="protocol"/>
            <action content="Dismiss" arguments="dismiss" activationType="system"/>
            <action content="Hidden" arguments="x" placement="contextMenu"/>
          </actions>
        </toast>
        """;

    [Fact]
    public void A_generic_toast_is_read_with_its_texts_inputs_and_buttons()
    {
        var toast = ToastStore.Parse(42, "Contoso.App", Generic, new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc))!;
        Assert.Equal((42L, "Contoso.App"), (toast.Id, toast.AppId));
        Assert.Equal("Meeting", toast.Title);
        Assert.Equal(["In 5 minutes", "Room 2"], toast.Body);
        Assert.Equal("Calendar", toast.Attribution);
        Assert.Null(toast.AppLogo); // web pictures aren't fetched
        Assert.Equal(("action=open&id=7", "foreground", "reminder"), (toast.Launch, toast.ActivationType, toast.Scenario));
        Assert.Equal(["Send", "Open site", "Dismiss"], toast.Actions.Select(a => a.Content)); // context-menu entries left out
        Assert.Equal(("send", "reply"), (toast.Actions[0].Arguments, toast.Actions[0].InputId));
        Assert.Equal("protocol", toast.Actions[1].ActivationType);
        Assert.Equal(["reply", "when"], toast.Inputs.Select(i => i.Id));
        Assert.Equal([("5", "5 minutes"), ("15", "15 minutes")], toast.Inputs[1].Choices);
    }

    [Fact]
    public void Older_templates_and_broken_payloads()
    {
        var old = ToastStore.Parse(1, "App", "<toast><visual><binding template=\"ToastText02\"><text id=\"1\">Title</text><text id=\"2\">Body</text></binding></visual></toast>", DateTime.UtcNow)!;
        Assert.Equal(("Title", "Body"), (old.Title, old.Body.Single()));
        Assert.Equal("", old.Launch);
        Assert.Null(ToastStore.Parse(2, "App", "<tile/>", DateTime.UtcNow));
        Assert.Null(ToastStore.Parse(3, "App", "not xml", DateTime.UtcNow));
    }

    [Fact]
    public void Only_pictures_on_this_pc_are_shown()
    {
        var file = Path.GetTempFileName();
        try
        {
            Assert.Equal(file, ToastStore.LocalFile(new Uri(file).AbsoluteUri));
            Assert.Equal(file, ToastStore.LocalFile(file));
            Assert.Null(ToastStore.LocalFile("https://example.com/a.png"));
            Assert.Null(ToastStore.LocalFile("ms-appx:///Assets/logo.png"));
            Assert.Null(ToastStore.LocalFile(file + ".missing"));
            Assert.Null(ToastStore.LocalFile(null));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("Contoso.App", "x", "foreground", true, ToastActivation.Way.Activator)]
    [InlineData("Contoso.App", "x", "background", true, ToastActivation.Way.Activator)]
    [InlineData("Contoso.App", "x", "foreground", false, ToastActivation.Way.Start)]
    [InlineData("Contoso.App", "x", "background", false, ToastActivation.Way.Nothing)]
    [InlineData("Contoso_8wekyb3d8bbwe!App", "x", "foreground", false, ToastActivation.Way.Package)]
    [InlineData("Contoso.App", "https://example.com/", "protocol", false, ToastActivation.Way.Protocol)]
    [InlineData("Contoso.App", "not a link", "protocol", false, ToastActivation.Way.Start)]
    [InlineData("Contoso.App", "dismiss", "system", true, ToastActivation.Way.Dismiss)]
    [InlineData("Contoso.App", "snooze", "system", true, ToastActivation.Way.Nothing)]
    public void A_click_reaches_the_program_the_way_windows_would(string app, string arguments, string type, bool activator, ToastActivation.Way way) =>
        Assert.Equal(way, ToastActivation.WayFor(app, arguments, type, activator));

    [Fact]
    public void Only_notifications_that_came_while_hde_runs_pop_up()
    {
        var start = new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);
        WindowsToast At(long id, DateTime when) => ToastStore.Parse(id, "App", "<toast><visual><binding><text>t</text></binding></visual></toast>", when)!;
        var read = new[] { At(1, start.AddHours(-1)), At(2, start.AddMinutes(2)), At(3, start.AddMinutes(1)), At(4, start.AddMinutes(-30)) };
        Assert.Empty(WindowsNotifications.New(new HashSet<long>(), read, first: true, start)); // what was there before HDE
        Assert.Equal([3L, 2L], WindowsNotifications.New(new HashSet<long> { 1 }, read, first: false, start).Select(t => t.Id)); // oldest first; 4 is old
    }
}

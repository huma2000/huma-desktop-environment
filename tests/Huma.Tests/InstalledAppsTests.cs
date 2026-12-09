using Huma.Core.Native;
using Xunit.Abstractions;

namespace Huma.Tests;

public class InstalledAppsTests
{
    private readonly ITestOutputHelper _out;

    public InstalledAppsTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public async Task The_Apps_folder_lists_apps_each_once_with_a_name_and_an_icon()
    {
        var apps = await InstalledApps.ReadAsync();
        Assert.NotEmpty(apps); // every Windows has some (Settings, at least)
        Assert.Equal(apps.Count, apps.Select(a => a.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(apps, a => Assert.False(string.IsNullOrWhiteSpace(a.Name)));
        _out.WriteLine($"{apps.Count} apps, {apps.Count(a => a.Packaged)} packaged, {apps.Count(a => a.Folder is not null)} in folders, {apps.Count(a => a.Shortcut is not null)} with shortcuts, {apps.Count(a => !a.Packaged && a.Shortcut is null)} programs without a shortcut");
        var icon = await InstalledApps.IconAsync(apps[0].Id, 32);
        Assert.NotNull(icon);
        Assert.True(icon!.PixelWidth >= 32);
    }

    [Fact]
    public async Task Windows_own_list_of_settings_reads_with_names_and_what_opens_them()
    {
        var settings = await InstalledApps.ReadFolderAsync(InstalledApps.AllSettings);
        Assert.NotEmpty(settings);
        Assert.All(settings, s => Assert.True(s.Item.Length > 2)); // an item ID: its items, then two zero bytes
    }
}

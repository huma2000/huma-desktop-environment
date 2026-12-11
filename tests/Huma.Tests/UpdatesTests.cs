namespace Huma.Tests;

/// <summary>v0.33: looking for a new version on GitHub.</summary>
public class UpdatesTests
{
    [Theory]
    [InlineData("v0.33.0", "0.33.0")]
    [InlineData("v0.33", "0.33.0")]
    [InlineData("0.34.2", "0.34.2")]
    [InlineData("HUMA-1.0.0-beta", "1.0.0")]
    [InlineData("v1", "1.0.0")]
    public void Tags_are_read_as_versions(string tag, string version) => Assert.Equal(new Version(version), Updates.ParseVersion(tag));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    public void Tags_that_arent_versions(string? tag) => Assert.Null(Updates.ParseVersion(tag));

    [Fact]
    public void Reads_a_release()
    {
        const string json = """
        {
          "tag_name": "v0.34.0", "draft": false, "prerelease": false,
          "html_url": "https://github.com/huma2000/huma-desktop-environment/releases/tag/v0.34.0",
          "body": "  What's new  ",
          "assets": [
            { "name": "notes.txt", "browser_download_url": "https://github.com/huma2000/huma-desktop-environment/releases/download/v0.34.0/notes.txt" },
            { "name": "HUMA-0.34.0-x64.msi", "digest": "sha256:ABCDEF",
              "browser_download_url": "https://github.com/huma2000/huma-desktop-environment/releases/download/v0.34.0/HUMA-0.34.0-x64.msi" }
          ]
        }
        """;
        var release = Updates.Parse(json)!;
        Assert.Equal(new Version(0, 34, 0), release.Version);
        Assert.Equal("What's new", release.Notes);
        Assert.EndsWith("/HUMA-0.34.0-x64.msi", release.Installer);
        Assert.Equal("abcdef", release.InstallerSha256);
        Assert.EndsWith("/tag/v0.34.0", release.Page);
    }

    [Fact]
    public void Drafts_prereleases_and_installers_from_elsewhere_are_left_out()
    {
        Assert.Null(Updates.Parse("""{ "tag_name": "v0.34.0", "prerelease": true }"""));
        Assert.Null(Updates.Parse("""{ "tag_name": "v0.34.0", "draft": true }"""));
        var elsewhere = Updates.Parse("""
            { "tag_name": "v0.34.0", "html_url": "https://evil.example/x",
              "assets": [ { "name": "HUMA-0.34.0-x64.msi", "browser_download_url": "https://evil.example/HUMA-0.34.0-x64.msi" } ] }
            """)!;
        Assert.Null(elsewhere.Installer);
        Assert.Equal("https://github.com/huma2000/huma-desktop-environment/releases", elsewhere.Page);
    }

    [Fact]
    public void Looks_once_a_day_when_on()
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(Updates.Due(true, null, now));
        Assert.False(Updates.Due(false, null, now));
        Assert.False(Updates.Due(true, now.AddHours(-23), now));
        Assert.True(Updates.Due(true, now.AddHours(-25), now));
        Assert.True(Updates.Due(true, now.AddDays(2), now)); // the clock went back
    }
}

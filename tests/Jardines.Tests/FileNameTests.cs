using Jardines.Services;

namespace Jardines.Tests;

/// <summary>Renaming an icon in a drawn garden must only ever rename it, never move it.</summary>
public class FileNameTests
{
    [Theory]
    [InlineData("Report 2026.pdf")]
    [InlineData("notes")]
    [InlineData(".gitignore")]
    [InlineData("Año nuevo – resumen.docx")]
    public void Ordinary_names_are_accepted(string name) => Assert.True(FileNames.IsValidName(name));

    [Theory]
    [InlineData(@"..\escape.txt")]       // would move the file up a folder
    [InlineData(@"sub\file.txt")]
    [InlineData("sub/file.txt")]
    [InlineData(@"C:\Windows\x.txt")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("what?.txt")]
    [InlineData("a<b>.txt")]
    [InlineData("pipe|name")]
    [InlineData("quote\"d")]
    [InlineData("trailing.")]            // Windows drops the dot silently
    [InlineData("trailing ")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Paths_and_names_Windows_refuses_are_rejected(string? name) => Assert.False(FileNames.IsValidName(name));
}

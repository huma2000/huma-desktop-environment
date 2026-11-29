namespace Jardines.Services;

public static class DesktopPaths
{
    public static readonly string UserDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>
    /// Full path to explorer.exe. Starting it by bare name would make Windows look in Jardines'
    /// own folder first, where a planted explorer.exe could run instead.
    /// </summary>
    public static readonly string Explorer = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
}

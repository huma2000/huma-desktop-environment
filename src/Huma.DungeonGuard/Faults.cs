namespace Huma.DungeonGuard;

/// <summary>
/// What the guard does with a failure about one program: it's noted and the guard goes on, whatever
/// it was. The guard runs for every user of the PC; one odd program (a broken icon, a file that
/// changes under it) must never end it, or stop it from starting again, leaving every locked program
/// unable to open.
/// </summary>
internal static class Faults
{
    /// <summary>A failure to note against one program and go on: anything but running out of memory.</summary>
    public static bool OneProgram(Exception ex) => ex is not OutOfMemoryException;
}

using System.Runtime.InteropServices;
using Microsoft.CommandPalette.Extensions;

namespace Jardines.CommandPalette;

/// <summary>The object the Command Palette asks for (by this class ID, written in the package manifest).</summary>

[Guid("7af585e0-c1c8-408d-9e56-d91bb277a010")]
public sealed partial class JardinesExtension : IExtension, IDisposable
{
    private readonly ManualResetEvent _released;
    private readonly JardinesCommands _commands = new();

    public JardinesExtension(ManualResetEvent released) => _released = released;

    public object? GetProvider(ProviderType providerType) => providerType == ProviderType.Commands ? _commands : null;

    public void Dispose() => _released.Set();
}

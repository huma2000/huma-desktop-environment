using System.Resources;

namespace Jardines.Tests;

/// <summary>v0.20: what HUMA's core gives every module (until the core has its own test project).</summary>
public class CoreTests
{
    [Fact]
    public void Text_comes_from_whichever_module_registered_it()
    {
        // The Jardines module registered its strings when it loaded.
        Assert.Equal("By label", Loc.Get("SortByLabel"));
        Assert.Equal("NoModuleHasThisKey", Loc.Get("NoModuleHasThisKey"));

        // Registering the same strings again changes nothing.
        Loc.AddStrings(new ResourceManager("Jardines.Resources.Strings", typeof(Jardines.Services.GardenManager).Assembly));
        Assert.Equal("By label", Loc.Get("SortByLabel"));
    }
}

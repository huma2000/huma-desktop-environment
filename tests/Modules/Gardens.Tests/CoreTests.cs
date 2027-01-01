using System.Resources;

namespace Gardens.Tests;

/// <summary>v0.20: what HUMA's core gives every module (until the core has its own test project).</summary>
public class CoreTests
{
    [Fact]
    public void Text_comes_from_whichever_module_registered_it()
    {
        // The Gardens module registers its strings when it loads (made sure of here: run alone,
        // no other test has loaded it yet).
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(typeof(Gardens.Services.GardenManager).Module.ModuleHandle);
        Assert.Equal("By label", Loc.Get("SortByLabel"));
        Assert.Equal("NoModuleHasThisKey", Loc.Get("NoModuleHasThisKey"));

        // Registering the same strings again changes nothing.
        Loc.AddStrings(new ResourceManager("Gardens.Resources.Strings", typeof(Gardens.Services.GardenManager).Assembly));
        Assert.Equal("By label", Loc.Get("SortByLabel"));
    }
}

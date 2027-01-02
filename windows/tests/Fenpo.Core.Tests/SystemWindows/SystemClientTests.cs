using Fenpo.Core.SystemWindows;

namespace Fenpo.Core.Tests.SystemWindows;

public sealed class SystemClientTests
{
    private const string _family = "Milvasoft.Fenpo_5vqs18gpndnp6";
    private const string _store = @"C:\Program Files\WindowsApps";
    private const string _folder = _store + @"\Milvasoft.Fenpo_1.0.19.0_x64__5vqs18gpndnp6";

    [Fact]
    public void TheInstalledFenpoGetsIn() => Assert.True(SystemClient.IsFenpo(_family, _family, _folder, _folder + @"\Fenpo.exe", _store));

    [Theory]
    [InlineData(null, _folder, _folder + @"\Fenpo.exe")] // No package.
    [InlineData("Other.App_5vqs18gpndnp6", _folder, _folder + @"\Fenpo.exe")]
    [InlineData(_family, @"C:\Users\me\fenpo", @"C:\Users\me\fenpo\Fenpo.exe")] // Registered from a folder its user can change.
    [InlineData(_family, _store + @"\..\..\Users\me", @"C:\Users\me\Fenpo.exe")]
    [InlineData(_family, _folder, _folder + @"\createdump.exe")] // Another program of the package.
    [InlineData(_family, _folder, _folder + @"\sub\Fenpo.exe")]
    [InlineData(_family, _folder, @"C:\Users\me\Fenpo.exe")]
    [InlineData(_family, null, _folder + @"\Fenpo.exe")]
    [InlineData(_family, _folder, null)]
    public void NobodyElseDoes(string? family, string? folder, string? program) => Assert.False(SystemClient.IsFenpo(_family, family, folder, program, _store));

    [Fact]
    public void WithoutAFamilyNobodyDoes() => Assert.False(SystemClient.IsFenpo(string.Empty, string.Empty, _folder, _folder + @"\Fenpo.exe", _store));

    [Theory]
    [InlineData("Milvasoft.Fenpo_1.0.19.0_x64__5vqs18gpndnp6", true)]
    [InlineData("Milvasoft.Fenpo_1.0.19.0_neutral_split.language-tr__5vqs18gpndnp6", true)]
    [InlineData("Milvasoft.Fenpo_1.0.19.0_x64__aaaaaaaaaaaaa", false)]
    [InlineData("Milvasoft.FenpoCast_1.0.19.0_x64__5vqs18gpndnp6", false)]
    public void AFolderBelongsToItsFamily(string folder, bool belongs) => Assert.Equal(belongs, SystemClient.IsPackageOf(folder, _family));
}

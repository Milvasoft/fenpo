using Fenpo.Core.Transfers;

namespace Fenpo.Core.Tests.Transfers;

public class MimeTypesTests
{
    [Theory]
    [InlineData("IMG_1.JPG", true)]
    [InlineData("report.pdf", true)]
    [InlineData("setup.exe", false)]
    [InlineData("photo.jpg.lnk", false)]
    [InlineData("run.cmd", false)]
    [InlineData("noextension", false)]
    public void OnlyDocumentsOpenWithOneClick(string name, bool opens) => Assert.Equal(opens, MimeTypes.MayOpen(name));
}

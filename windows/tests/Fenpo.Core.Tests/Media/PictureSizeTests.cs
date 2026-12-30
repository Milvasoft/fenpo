using Fenpo.Core.Media;

namespace Fenpo.Core.Tests.Media;

public sealed class PictureSizeTests
{
    [Theory]
    [InlineData(2560, 1440, 1920, 1920, 1080)]
    [InlineData(1920, 1080, 1920, 1920, 1080)]
    [InlineData(1366, 768, 1920, 1366, 768)]
    [InlineData(1080, 1920, 1280, 720, 1280)]
    [InlineData(3440, 1440, 1920, 1920, 804)]
    public void TheShapeStaysAndTheSizeIsEven(int width, int height, uint most, uint sentWidth, uint sentHeight) => Assert.Equal((sentWidth, sentHeight), PictureSize.Fit(width, height, most));
}

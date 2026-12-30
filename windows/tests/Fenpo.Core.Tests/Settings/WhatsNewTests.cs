using Fenpo.Core.Settings;

namespace Fenpo.Core.Tests.Settings;

public sealed class WhatsNewTests
{
    [Fact]
    public void ShownOnceAfterAnUpdateAndNeverToSomeoneNew()
    {
        var updated = new AppSettings { FirstVersion = "1.0.3", SetupCompleted = true };

        Assert.True(WhatsNew.IsDue(updated));
        Assert.False(WhatsNew.IsDue(updated with { NewsSeen = WhatsNew.Edition }));
        Assert.False(WhatsNew.IsDue(updated with { SetupCompleted = false }));
        Assert.False(WhatsNew.IsDue(new AppSettings()));
    }
}

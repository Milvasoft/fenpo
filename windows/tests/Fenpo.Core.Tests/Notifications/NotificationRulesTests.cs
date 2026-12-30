using Fenpo.Core.Notifications;
using Fenpo.Core.Settings;

namespace Fenpo.Core.Tests.Notifications;

public sealed class NotificationRulesTests
{
    private static readonly TimeOnly _noon = new(12, 0);

    [Fact]
    public void ShowsWithoutRules() => Assert.Equal(NotificationShow.Show, NotificationRules.Decide(new AppSettings(), "app", _noon));

    [Fact]
    public void AppRuleCounts()
    {
        var settings = new AppSettings { PhoneApps = [new PhoneAppRule("a", "A", NotificationShow.ListOnly), new PhoneAppRule("b", "B", NotificationShow.WithoutText)] };

        Assert.Equal(NotificationShow.ListOnly, NotificationRules.Decide(settings, "a", _noon));
        Assert.Equal(NotificationShow.WithoutText, NotificationRules.Decide(settings, "b", _noon));
        Assert.Equal(NotificationShow.Show, NotificationRules.Decide(settings, "c", _noon));
    }

    [Fact]
    public void HidingTextDoesNotBringBackAListOnlyApp()
    {
        var settings = new AppSettings { HideNotificationText = true, PhoneApps = [new PhoneAppRule("a", "A", NotificationShow.ListOnly)] };

        Assert.Equal(NotificationShow.ListOnly, NotificationRules.Decide(settings, "a", _noon));
        Assert.Equal(NotificationShow.WithoutText, NotificationRules.Decide(settings, "b", _noon));
    }

    [Theory]
    [InlineData("22:00", "08:00", "23:30", true)]
    [InlineData("22:00", "08:00", "07:59", true)]
    [InlineData("22:00", "08:00", "08:00", false)]
    [InlineData("22:00", "08:00", "12:00", false)]
    [InlineData("13:00", "14:00", "13:00", true)]
    [InlineData("13:00", "14:00", "14:00", false)]
    [InlineData("09:00", "09:00", "09:00", false)]
    public void QuietHoursGoPastMidnight(string from, string to, string now, bool quiet)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var settings = new AppSettings { QuietHours = true, QuietFrom = TimeOnly.Parse(from, culture), QuietTo = TimeOnly.Parse(to, culture) };

        Assert.Equal(quiet ? NotificationShow.ListOnly : NotificationShow.Show, NotificationRules.Decide(settings, "a", TimeOnly.Parse(now, culture)));
    }

    [Fact]
    public void RemembersAnAppOnce()
    {
        var once = NotificationRules.Remember(new AppSettings(), "a", "A");

        Assert.Single(once.PhoneApps);
        Assert.Same(once, NotificationRules.Remember(once, "a", "Another name"));
        Assert.Same(once, NotificationRules.Remember(once, string.Empty, "Nameless"));
    }

    [Fact]
    public void RulesSurviveTheSettingsFile()
    {
        var folder = Directory.CreateTempSubdirectory();

        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            new JsonSettingsStore(path).Update(s => s with { QuietHours = true, QuietFrom = new TimeOnly(23, 15), PhoneApps = [new PhoneAppRule("a", "A", NotificationShow.WithoutText)] });
            var read = new JsonSettingsStore(path).Current;

            Assert.Equal(new TimeOnly(23, 15), read.QuietFrom);
            Assert.Equal(new PhoneAppRule("a", "A", NotificationShow.WithoutText), Assert.Single(read.PhoneApps));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}

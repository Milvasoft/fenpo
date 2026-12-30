using Fenpo.Core.Settings;

namespace Fenpo.Core.Tests.Settings;

public sealed class ArrangementTests
{
    [Fact]
    public void NothingSavedIsTheDefaultOrderWithEverythingOn()
    {
        var settings = new AppSettings();

        Assert.Equal(Enum.GetValues<AppPart>(), Arrangement.Menu(settings));
        Assert.Equal(Enum.GetValues<HomeCard>(), Arrangement.Cards(settings));
        Assert.All(Enum.GetValues<AppPart>(), part => Assert.True(settings.IsOn(part)));
    }

    [Fact]
    public void WhatANewVersionBringsComesAfterItsNeighbourAndStrangersGo()
    {
        var list = Arrangement.Of<AppPart>([new("Camera"), new("Messages", false), new("FromTheFuture"), new("Messages"), new("Files")]);

        Assert.Equal(["Notifications", "Camera", "Control", "Computers", "Notes", "Activity", "Messages", "Calls", "Files", "Clipboard"], list.Select(i => i.Id));
        Assert.Equal(["Messages"], list.Where(i => !i.Shown).Select(i => i.Id));
    }

    [Fact]
    public void MovesOnePlaceAndStopsAtTheEnds()
    {
        var list = Arrangement.Of<HomeCard>([]);

        Assert.Equal(["Shortcuts", "PhoneControls", "Media", "Notifications", "Clipboard", "SendFiles", "Transfers"], Arrangement.Move(list, "Media", up: true).Select(i => i.Id));
        Assert.Equal(["Shortcuts", "PhoneControls", "Notifications", "Clipboard", "Media", "SendFiles", "Transfers"], Arrangement.Move(list, "Media", up: false).Select(i => i.Id));
        Assert.Same(list, Arrangement.Move(list, "Shortcuts", up: true));
        Assert.Same(list, Arrangement.Move(list, "Transfers", up: false));
        Assert.Same(list, Arrangement.Move(list, "Nothing", up: true));
    }

    [Fact]
    public void APartThatIsOffTakesItsCardAlong()
    {
        var settings = new AppSettings { MenuParts = Arrangement.Show(Arrangement.Of<AppPart>([]), nameof(AppPart.Files), false) };

        Assert.False(settings.IsOn(AppPart.Files));
        Assert.DoesNotContain(AppPart.Files, Arrangement.Menu(settings));
        Assert.Equal([HomeCard.Shortcuts, HomeCard.PhoneControls, HomeCard.Notifications, HomeCard.Media, HomeCard.Clipboard], Arrangement.Cards(settings));
        Assert.Equal([HomeCard.Shortcuts, HomeCard.PhoneControls, HomeCard.Media, HomeCard.Clipboard], Arrangement.Cards(settings with { HomeCards = [new("Notifications", false)] }));
    }

    [Fact]
    public void AShortcutGoesWithItsPart()
    {
        var settings = new AppSettings { MenuParts = [new("Notes", false)], Shortcuts = [new("Call"), new("Share", false)] };

        Assert.Equal([Shortcut.PhoneSound, Shortcut.PcSound, Shortcut.Microphone, Shortcut.Photo, Shortcut.Scan, Shortcut.Call, Shortcut.PcScreen, Shortcut.PhonePage], Arrangement.Shortcuts(settings));
    }

    [Fact]
    public void ASwitchCountsOnlyWhileItsPartIsOn()
    {
        var settings = new AppSettings();
        var off = settings with { MenuParts = [new("Clipboard", false), new("Files", false), new("Calls", false), new("Notifications", false)] };

        Assert.True(settings.ClipboardShared && settings.LocalSendOn && settings.TakesPhotoBackup);
        Assert.False(off.ClipboardShared || off.LocalSendOn || off.TakesPhotoBackup);
        Assert.False((settings with { ShareClipboard = false }).ClipboardShared);
    }

    [Fact]
    public void SurvivesTheFileAlsoWithItemsOfANewerVersion()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");

        try
        {
            new JsonSettingsStore(path).Update(s => s with { MenuParts = [new("Camera"), new("Telepathy", false), new("Files", false)] });
            var read = new JsonSettingsStore(path).Current;

            Assert.Equal([AppPart.Notifications, AppPart.Messages, AppPart.Calls, AppPart.Clipboard, AppPart.Camera, AppPart.Control, AppPart.Computers, AppPart.Notes, AppPart.Activity], Arrangement.Menu(read).Order());
            Assert.DoesNotContain("ClipboardShared", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }
}

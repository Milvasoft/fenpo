using Fenpo.Core.Settings;

namespace Fenpo.Core.Tests.Settings;

public sealed class PhoneControlTests
{
    [Theory]
    [InlineData(PhoneControl.Off)]
    [InlineData(PhoneControl.SeeAndUse)]
    [InlineData(PhoneControl.WatchOnly)]
    [InlineData(PhoneControl.InputOnly)]
    public void WhatIsChosenIsReadBack(PhoneControl control) => Assert.Equal(control, new AppSettings().WithPhone(control).OfPhone());

    [Fact]
    public void AYesCoversTheScreenAndTheMouse()
    {
        var settings = new AppSettings { PcScreenOnPhone = true }.WithPhone(PhoneControl.SeeAndUse);

        Assert.True(settings.PcScreenOnPhone);
        Assert.True(settings.PcInputEnabled);
    }
}

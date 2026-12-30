using Fenpo.Core.Pages;

namespace Fenpo.Core.Tests.Pages;

public sealed class OpenPageTextTests
{
    [Theory]
    [InlineData("example.org/a?b=1", "https://example.org/a?b=1")]
    [InlineData("https://example.org/", "https://example.org/")]
    [InlineData("http://192.168.1.20:8080/x", "http://192.168.1.20:8080/x")]
    [InlineData("example.org:8443/x", "https://example.org:8443/x")]
    [InlineData("  example.org  ", "https://example.org/")]
    [InlineData("tr.wikipedia.org/wiki/Gökçeada", "https://tr.wikipedia.org/wiki/G%C3%B6k%C3%A7eada")]
    public void AnAddressBarGivesAnAddress(string shown, string address) => Assert.Equal(address, OpenPageText.Address(shown));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hava durumu")]
    [InlineData("kedi")]
    [InlineData("chrome://settings")]
    [InlineData("edge://newtab")]
    [InlineData("about:blank")]
    [InlineData("file:///C:/a.html")]
    [InlineData("localhost:3000")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://[::1]/")]
    [InlineData("https://user:secret@example.org/")]
    [InlineData("view-source:https://example.org")]
    public void WhatOnlyThisPcCanOpenIsNoAddress(string? shown) => Assert.Null(OpenPageText.Address(shown));

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc", 83, "https://www.youtube.com/watch?v=abc&t=83s")]
    [InlineData("https://www.youtube.com/watch?v=abc&t=10s&list=x", 83, "https://www.youtube.com/watch?v=abc&list=x&t=83s")]
    [InlineData("https://youtu.be/abc", 83, "https://youtu.be/abc?t=83s")]
    [InlineData("https://vimeo.com/123", 83, "https://vimeo.com/123#t=83s")]
    [InlineData("https://www.youtube.com/", 83, "https://www.youtube.com/")]
    [InlineData("https://www.youtube.com/watch?v=abc", 3, "https://www.youtube.com/watch?v=abc")]
    [InlineData("https://notyoutube.com/watch?v=abc", 83, "https://notyoutube.com/watch?v=abc")]
    public void AVideoGoesOnWhereItWas(string address, int seconds, string expected) => Assert.Equal(expected, OpenPageText.At(address, TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void WithoutAPositionTheAddressStays() => Assert.Equal("https://youtu.be/abc", OpenPageText.At("https://youtu.be/abc", null));

    [Theory]
    [InlineData("Haberler - Google Chrome", "Haberler - Google Chrome", false)]
    [InlineData("Haberler - Google Chrome", "Haberler - Google Chrome (Gizli)", true)]
    [InlineData("Haberler - Google Chrome", "Haberler - Google Chrome (Incognito)", true)]
    [InlineData("Haberler - Google Chrome", "Haberler - Google Chrome - Sena", false)]
    [InlineData("Kedi (hayvan) - Google Chrome", "Kedi (hayvan) - Google Chrome", false)]
    [InlineData("Haberler - [InPrivate] - Microsoft Edge", "Haberler - [InPrivate] - Microsoft Edge", true)]
    [InlineData("Haberler — Mozilla Firefox", "Haberler — Mozilla Firefox", false)]
    [InlineData("Haberler — Mozilla Firefox Gizli Gezinti", "Haberler — Mozilla Firefox Gizli Gezinti", true)]
    [InlineData("Mozilla Firefox Private Browsing", "Mozilla Firefox Private Browsing", true)]
    public void APrivateWindowIsKnownInEveryLanguage(string title, string spoken, bool isPrivate) => Assert.Equal(isPrivate, OpenPageText.IsPrivate(title, spoken));

    [Theory]
    [InlineData("Kedi - Vikipedi - Google Chrome", "Kedi - Vikipedi")]
    [InlineData("Kedi - Microsoft\u200B Edge", "Kedi")]
    [InlineData("Kedi — Mozilla Firefox", "Kedi")]
    [InlineData("Google Chrome", "Google Chrome")]
    public void TheBrowsersNameIsLeftOut(string title, string expected) => Assert.Equal(expected, OpenPageText.PageTitle(title));
}

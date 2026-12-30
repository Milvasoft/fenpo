using Fenpo.Core.Calls;
using Fenpo.Core.Contacts;

namespace Fenpo.Core.Tests.Calls;

public sealed class DialTextTests
{
    private static readonly ContactNumber[] _contacts = [new("Ayşe", "+90 555 000 00 02"), new("Mert", "0555 111 1111"), new("Mert", "0212 000 0000"), new("Okul Ayşegül", "444 0 555")];

    [Theory]
    [InlineData("+90 (555) 000-00-02", "+905550000002")]
    [InlineData("112", "112")]
    [InlineData("*100#", "*100#")]
    [InlineData("0212.000/0000", "02120000000")]
    [InlineData("Ayşe", null)]
    [InlineData("555+1", null)]
    [InlineData("555,,1", null)]
    [InlineData("+", null)]
    [InlineData("  ", null)]
    [InlineData("123456789012345678901234567890123", null)]
    public void NumbersAreCleaned(string text, string? expected) => Assert.Equal(expected, DialText.Clean(text));

    [Fact]
    public void ANameIsCalledOnlyWhenItHasOneNumber()
    {
        Assert.Equal("+905550000002", DialText.NumberOf("ayşe", _contacts));
        Assert.Null(DialText.NumberOf("Mert", _contacts));
        Assert.Null(DialText.NumberOf("Selin", _contacts));
        Assert.Equal("05323334455", DialText.NumberOf("0532 333 44 55", _contacts));
    }

    [Fact]
    public void SuggestionsComeByNameAndNumber()
    {
        Assert.Equal(["Ayşe", "Okul Ayşegül"], DialText.Suggest("ayş", _contacts).Select(c => c.Name));
        Assert.Equal(["+90 555 000 00 02"], DialText.Suggest("0555 000", _contacts).Select(c => c.Number));
        Assert.Empty(DialText.Suggest(" ", _contacts));
    }
}

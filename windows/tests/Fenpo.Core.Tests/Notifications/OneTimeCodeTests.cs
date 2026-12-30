using Fenpo.Core.Notifications;

namespace Fenpo.Core.Tests.Notifications;

public sealed class OneTimeCodeTests
{
    [Theory]
    [InlineData("Banka", "Doğrulama kodunuz: 482913. Kimseyle paylaşmayın.", "482913")]
    [InlineData("Google", "G-482913 is your Google verification code.", "482913")]
    [InlineData("WhatsApp", "WhatsApp kodun: 482-913", "482913")]
    [InlineData("Mesajlar", "TEK KULLANIMLIK ŞİFRENİZ 4829", "4829")]
    [InlineData("Banka", "1.250,00 TL tutarındaki işleminiz için şifre: 731904", "731904")]
    [InlineData("Banka", "Son 4 hanesi 5512 olan kartınızla 250 TL'lik alışveriş için onay kodu 903417", "903417")]
    [InlineData("Banka", "5512 ile biten kartınız için kod 90341", "90341")]
    [InlineData("Your code is 6120", "Do not share it", "6120")]
    [InlineData("Doğrulama kodu", "482 913", "482913")]
    [InlineData("Shop", "Your code: 7F3K9Q", "7F3K9Q")]
    [InlineData("Shop", "Your code: ١٢٣٤", "١٢٣٤")]
    [InlineData("Shop", "In 2026 your code 88123 expires in 10 minutes", "88123")]
    [InlineData("Apple", "Your Apple Account Code is: 114223. Don't share it with anyone. @apple.com #114223", "114223")]
    public void FindsTheCode(string title, string text, string code) => Assert.Equal(code, OneTimeCode.Find(title, text));

    [Theory]
    [InlineData("Ayşe", "Saat 18:30’da 1453 numaralı otobüse bin")]
    [InlineData("Kargo", "Takip numaranız 73190412")]
    [InlineData("Banka", "Hesabınıza 12500 TL geldi. Şifrenizi kimseyle paylaşmayın.")]
    [InlineData("Banka", "Şifreniz değişti. Siz değilseniz 0850 222 0 000’ı arayın.")]
    [InlineData("Banka", "Şifrenizi 0532 123 4567 numarasından alın")]
    [InlineData("Market", "İndirim kodu: BAHAR")]
    [InlineData("Haber", "Kodlama dersi 29.12.2026 tarihinde")]
    [InlineData("Ayşe", "Kodak filmi 4800 lira")]
    public void LeavesOtherNumbersAlone(string title, string text) => Assert.Null(OneTimeCode.Find(title, text));
}

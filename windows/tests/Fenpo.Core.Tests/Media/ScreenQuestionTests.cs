using Fenpo.Core.Media;

namespace Fenpo.Core.Tests.Media;

public sealed class ScreenQuestionTests
{
    private readonly Clock _clock = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheAnswerCounts(bool yes)
    {
        var question = new ScreenQuestion(_clock);
        var id = question.Open()!;
        Assert.True(question.IsOpen);

        var answer = question.WaitAsync(id);
        question.Answer("another", !yes);
        question.Answer(id, yes);

        Assert.Equal(yes, await answer);
        Assert.False(question.IsOpen);
    }

    [Fact]
    public async Task NoAnswerIsANo()
    {
        var question = new ScreenQuestion(TimeProvider.System, TimeSpan.FromMilliseconds(20));

        Assert.False(await question.WaitAsync(question.Open()!));
        Assert.False(question.IsOpen);
    }

    [Fact]
    public async Task OnlyOneAtATime()
    {
        var question = new ScreenQuestion(_clock);
        var id = question.Open()!;
        Assert.Null(question.Open());

        question.Answer(id, true);
        await question.WaitAsync(id);
        Assert.NotNull(question.Open());
    }

    [Fact]
    public async Task RestsAfterANo()
    {
        var question = new ScreenQuestion(_clock);
        var id = question.Open()!;
        question.Answer(id, false);
        await question.WaitAsync(id);

        Assert.Null(question.Open());
        _clock.Now += TimeSpan.FromSeconds(29);
        Assert.Null(question.Open());
        _clock.Now += TimeSpan.FromSeconds(2);
        Assert.NotNull(question.Open());
    }

    [Fact]
    public async Task AllowedInTheSettingsIsAYes()
    {
        var question = new ScreenQuestion(_clock);
        var id = question.Open()!;
        question.Allow();

        Assert.True(await question.WaitAsync(id));
    }

    [Fact]
    public async Task TakenBackIsNoAnswer()
    {
        var question = new ScreenQuestion(_clock);
        var id = question.Open()!;
        question.TakeBack();

        Assert.Null(await question.WaitAsync(id));
        Assert.NotNull(question.Open());
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}

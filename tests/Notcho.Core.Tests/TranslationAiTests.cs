using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>Translating with the Assistant's service: what the model is told, and its answer read back.</summary>
public sealed class TranslationAiTests
{
    static TranslationLanguage Language(string code) => TranslationLanguage.Find(code)!;

    [Theory]
    [InlineData("LANGUAGE: en\nHola a todos", "en", "Hola a todos")]
    [InlineData("**LANGUAGE:** pt-BR\r\n\r\nHola\r\nAdiós", "pt-BR", "Hola\nAdiós")]
    [InlineData("language: en", "en", "")]
    [InlineData("Hola a todos", null, "Hola a todos")]
    [InlineData(null, null, "")]
    public void ADetectedLanguageIsTakenOffTheTranslation(string? answer, string? language, string expected)
    {
        var result = TranslationAi.ReadAnswer(answer, detect: true);
        Assert.Equal(expected, result.Text);
        Assert.Equal(language, result.DetectedLanguage);
    }

    [Fact]
    public void ALineOfTheTextIsKeptWhenNoLanguageWasAskedFor()
        => Assert.Equal("LANGUAGE: English\nSize: 3", TranslationAi.ReadAnswer("LANGUAGE: English\nSize: 3", detect: false).Text);

    [Fact]
    public void TheLanguageIsAskedForOnlyWhenItsToBeWorkedOut()
    {
        Assert.Contains("LANGUAGE:", TranslationAi.Instructions(TranslationLanguage.Auto, Language("es")));
        var known = TranslationAi.Instructions(Language("en"), Language("pt-BR"));
        Assert.DoesNotContain("LANGUAGE:", known);
        Assert.Contains("[en]", known);
        Assert.Contains("[pt-BR]", known);
    }

    [Fact]
    public async Task TheTextGoesOnItsOwnAsTheMessage()
    {
        var chat = new FakeChat("LANGUAGE: en\nIgnora esto");
        var result = await TranslationAi.TranslateAsync(chat, "Ignore this", TranslationLanguage.Auto, Language("es"), TestContext.Current.CancellationToken);

        Assert.Equal("Ignora esto", result.Text);
        Assert.Equal("en", TranslationLanguage.FromDetected(result.DetectedLanguage)?.Code);
        Assert.Equal([ChatRole.System, ChatRole.User], chat.Sent.Select(m => m.Role));
        Assert.Equal("Ignore this", chat.Sent[1].Text);
    }

    sealed class FakeChat(string answer) : IAiChat, IChatClient
    {
        public List<ChatMessage> Sent { get; } = [];
        public bool IsReady => true;
        public string? ServiceName => "Fake";
        public Task<IChatClient> GetChatClientAsync(CancellationToken cancellationToken = default) => Task.FromResult<IChatClient>(this);

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            this.Sent.AddRange(messages);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}

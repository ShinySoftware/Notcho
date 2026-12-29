using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The computer's own model as an Assistant service: its provider line kept by name, when Settings offers it and what
/// its row says, the conversation as the model is asked it, and its stream of whole-reply snapshots handed on as
/// Microsoft.Extensions.AI's updates, against a fake model in place of the system's.
/// </summary>
public sealed class OnDeviceModelTests
{
    /// <summary>Plays the snapshots given, then the end (or the failure), and keeps the request it was asked.</summary>
    sealed class FakeModel(params OnDeviceUpdate[] updates) : IOnDeviceModel
    {
        public OnDeviceRequest? Asked { get; private set; }
        public OnDeviceModelException? Fails { get; init; }
        public OnDeviceModelState State { get; init; } = OnDeviceModelState.Available;
        public int ContextSize => 4096;

        public async IAsyncEnumerable<OnDeviceUpdate> RespondAsync(OnDeviceRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            this.Asked = request;
            foreach (var update in updates)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return update;
            }
            if (this.Fails != null)
                throw this.Fails;
        }
    }

    static OnDeviceChatClient Client(IOnDeviceModel model) => new(model, AiProviderInfo.OnDeviceModelId, e => $"said: {e}");

    static async Task<List<ChatResponseUpdate>> Stream(IChatClient client, IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken ct = default)
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync(messages, options, ct))
            updates.Add(update);
        return updates;
    }

    // ---- The provider ----

    [Fact]
    public void ItsLineIsKeptByNameAndReadBack()
    {
        var provider = new AiProvider("abc123", AiProviderKind.OnDevice, AiProviderInfo.OnDeviceModelId, null, "Apple Intelligence");
        var line = provider.Format();
        Assert.Equal("abc123|OnDevice|system||Apple Intelligence", line);
        Assert.Equal(provider, AiProvider.Parse(line));
    }

    [Fact]
    public void ItNeedsNoKeyAddressOrToolsAndSaysItsSmallContext()
    {
        var info = AiProviderInfo.For(AiProviderKind.OnDevice);
        Assert.False(info.NeedsKey);
        Assert.False(info.TakesKey);
        Assert.False(info.EndpointEditable);
        Assert.Null(info.Endpoint);
        Assert.False(info.TakesTools);
        Assert.Equal(4096, info.ContextWindow);
        Assert.Equal(AiProviderInfo.OnDeviceModelId, info.DefaultModel);
        // Every other kind still takes the chips' tools.
        Assert.All(AiProviderInfo.All.Where(i => i.Kind != AiProviderKind.OnDevice), i => Assert.True(i.TakesTools));
    }

    [Theory]
    [InlineData(OnDeviceModelState.Available, true)]
    [InlineData(OnDeviceModelState.IntelligenceOff, true)]
    [InlineData(OnDeviceModelState.NotReady, true)]
    [InlineData(OnDeviceModelState.NotEligible, false)]
    [InlineData(OnDeviceModelState.Unsupported, false)]
    public void ItsOfferedOnlyWhereTheSystemHasIt(OnDeviceModelState state, bool offered)
        => Assert.Equal(offered, OnDeviceRules.Offers(state));

    [Fact]
    public void AHeadWithoutOneNeverOffersItAndSaysWhyOneSyncedInCantAnswer()
    {
        Assert.False(OnDeviceRules.Offers(null));
        Assert.Equal(OnDeviceModelState.Unsupported, OnDeviceRules.Problem(null));
        Assert.Null(OnDeviceRules.Problem(OnDeviceModelState.Available));
        Assert.Equal(OnDeviceModelState.IntelligenceOff, OnDeviceRules.Problem(OnDeviceModelState.IntelligenceOff));
        Assert.Equal(OnDeviceModelState.NotReady, OnDeviceRules.Problem(OnDeviceModelState.NotReady));
        Assert.Equal(OnDeviceModelState.NotEligible, OnDeviceRules.Problem(OnDeviceModelState.NotEligible));
    }

    // ---- The request ----

    [Fact]
    public void SystemMessagesAreItsInstructionsAndTheLastMessageItsPrompt()
    {
        var request = OnDeviceChatClient.ToRequest(
        [
            new(ChatRole.System, "You are the Assistant."),
            new(ChatRole.User, "My name is Sam."),
            new(ChatRole.Assistant, "Hello Sam."),
            new(ChatRole.System, "It is now Monday."),
            new(ChatRole.User, "What's my name?")
        ], new ChatOptions { Instructions = "Be brief.", Temperature = 0.5f, MaxOutputTokens = 200 });

        Assert.Equal($"{OnDeviceChatClient.NoTools}\n\nBe brief.\n\nYou are the Assistant.\n\nIt is now Monday.", request.Instructions);
        Assert.Equal([new OnDeviceTurn(true, "My name is Sam."), new OnDeviceTurn(false, "Hello Sam.")], request.History);
        Assert.Equal("What's my name?", request.Prompt);
        Assert.Equal(0.5f, request.Temperature);
        Assert.Equal(200, request.MaxOutputTokens);
    }

    [Fact]
    public void OnlyTextIsKeptAndARolesMessagesInARowAreOneTurn()
    {
        var request = OnDeviceChatClient.ToRequest(
        [
            new(ChatRole.User, "First."),
            new(ChatRole.User, [new TextContent("Second."), new DataContent(new byte[] { 1, 2, 3 }, "image/png")]),
            new(ChatRole.Assistant, [new FunctionCallContent("c1", "list_tasks")]),
            new(ChatRole.Tool, [new FunctionResultContent("c1", "[]")]),
            new(ChatRole.Assistant, "No tasks."),
            new(ChatRole.User, "Thanks.")
        ], null);

        Assert.Equal(OnDeviceChatClient.NoTools, request.Instructions);
        Assert.Equal([new OnDeviceTurn(true, "First.\n\nSecond."), new OnDeviceTurn(false, "No tasks.")], request.History);
        Assert.Equal("Thanks.", request.Prompt);
        Assert.Null(request.Temperature);
        Assert.Null(request.MaxOutputTokens);
    }

    [Fact]
    public void AConversationEndingOnAReplyIsAskedToGoOn()
    {
        var request = OnDeviceChatClient.ToRequest([new(ChatRole.User, "Hi."), new(ChatRole.Assistant, "Hello.")], null);
        Assert.Equal(2, request.History.Count);
        Assert.Equal("", request.Prompt);
    }

    // ---- The stream ----

    [Fact]
    public async Task SnapshotsAreHandedOnAsWhatTheyAdd()
    {
        var model = new FakeModel(new("Hel"), new("Hello"), new("Hello"), new("Hello, Sam."), new("", true, 40, 5));
        var updates = await Stream(Client(model), [new(ChatRole.User, "Hi")]);

        var texts = updates.Where(u => u.Contents.OfType<TextContent>().Any()).Select(u => u.Text).ToList();
        Assert.Equal(["Hel", "lo", ", Sam."], texts);
        Assert.All(updates, u => Assert.Equal(ChatRole.Assistant, u.Role));
        Assert.Single(updates.Select(u => u.MessageId).Distinct());
        Assert.Single(updates.Select(u => u.ResponseId).Distinct());
        Assert.Equal("Hi", model.Asked!.Prompt);

        var last = updates[^1];
        Assert.Equal(ChatFinishReason.Stop, last.FinishReason);
        var usage = Assert.Single(last.Contents.OfType<UsageContent>()).Details;
        Assert.Equal(40, usage.InputTokenCount);
        Assert.Equal(5, usage.OutputTokenCount);
        Assert.Equal(45, usage.TotalTokenCount);
    }

    [Fact]
    public async Task TheWholeReplyIsTheSnapshotsJoined()
    {
        var model = new FakeModel(new("Paris"), new("Paris is the capital."), new("", true, 10, 4));
        var response = await Client(model).GetResponseAsync([new(ChatRole.User, "Capital of France?")]);
        Assert.Equal("Paris is the capital.", response.Text);
        Assert.Equal(ChatFinishReason.Stop, response.FinishReason);
        Assert.Equal(14, response.Usage?.TotalTokenCount);
    }

    [Fact]
    public async Task TokensTheSystemDoesntCountAreEstimatedFromTheText()
    {
        var model = new FakeModel(new("12345678"), new("", true));
        var updates = await Stream(Client(model), [new(ChatRole.User, "abcd")]);
        var usage = Assert.Single(updates[^1].Contents.OfType<UsageContent>()).Details;
        Assert.Equal(OnDeviceChatClient.Estimate(model.Asked!), usage.InputTokenCount);
        Assert.Equal(2, usage.OutputTokenCount);
    }

    [Fact]
    public async Task AReplyCutOffAtItsLongestSaysSo()
    {
        var model = new FakeModel(new("Long"), new("", true, 10, 50));
        var updates = await Stream(Client(model), [new(ChatRole.User, "Go on")], new ChatOptions { MaxOutputTokens = 50 });
        Assert.Equal(ChatFinishReason.Length, updates[^1].FinishReason);
    }

    [Fact]
    public void ASnapshotThatChangedEarlierTextHandsOnOnlyWhatsLonger()
    {
        Assert.Equal(" there", OnDeviceChatClient.Added("Hi", "Hi there"));
        Assert.Equal("!", OnDeviceChatClient.Added("Hi there", "Hi thar!!"));
        Assert.Equal("", OnDeviceChatClient.Added("Hi there", "Hi"));
    }

    [Fact]
    public async Task AFailureIsSaidInThePersonsWords()
    {
        var model = new FakeModel(new OnDeviceUpdate("Part")) { Fails = new OnDeviceModelException(OnDeviceModelError.ContextExceeded, "too long") };
        var updates = new List<ChatResponseUpdate>();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var update in Client(model).GetStreamingResponseAsync([new(ChatRole.User, "Hi")]))
                updates.Add(update);
        });
        Assert.Equal("said: ContextExceeded", error.Message);
        Assert.IsType<OnDeviceModelException>(error.InnerException);
        Assert.Equal("Part", Assert.Single(updates).Text);
    }

    [Fact]
    public async Task CancellingStopsTheReply()
    {
        using var cancel = new CancellationTokenSource();
        var model = new FakeModel(new("One"), new("One two"), new("", true));
        var updates = new List<ChatResponseUpdate>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var update in Client(model).GetStreamingResponseAsync([new(ChatRole.User, "Hi")], null, cancel.Token))
            {
                updates.Add(update);
                cancel.Cancel();
            }
        });
        Assert.Single(updates);
    }
}

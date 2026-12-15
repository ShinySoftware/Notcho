using Notcho.Chips;

namespace Notcho.Core.Tests;

/// <summary>
/// Voice inputs on keys of their own take turns with the microphone: the key pressed last has it, and the one that had
/// it lets go only if it's still using it.
/// </summary>
public sealed class VoiceInputsTests
{
    sealed class Input(string id) : IVoiceInput
    {
        public string Id => id;
        public bool IsListening { get; set; }
        public int LetGo { get; private set; }

        public Task LetGoAsync()
        {
            this.LetGo++;
            this.IsListening = false;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task TheOneListening_LetsGo()
    {
        var inputs = new VoiceInputs();
        var dictation = new Input("dictation");
        var assistant = new Input("assistant");
        await inputs.TakeAsync(dictation);
        dictation.IsListening = true;

        var letGo = await inputs.TakeAsync(assistant);

        Assert.Same(dictation, letGo);
        Assert.Equal(1, dictation.LetGo);
        Assert.False(dictation.IsListening);
        Assert.Same(assistant, inputs.Holder);
    }

    [Fact]
    public async Task OneThatsDone_IsLeftAlone()
    {
        var inputs = new VoiceInputs();
        var dictation = new Input("dictation");
        var assistant = new Input("assistant");
        await inputs.TakeAsync(dictation);

        Assert.Null(await inputs.TakeAsync(assistant));
        Assert.Equal(0, dictation.LetGo);
    }

    [Fact]
    public async Task TakingItAgain_NeverStopsItself()
    {
        var inputs = new VoiceInputs();
        var assistant = new Input("assistant") { IsListening = true };
        await inputs.TakeAsync(assistant);

        Assert.Null(await inputs.TakeAsync(assistant));
        Assert.Equal(0, assistant.LetGo);
        Assert.True(assistant.IsListening);
    }

    [Fact]
    public async Task BackAndForth_EachLetsTheOtherGo()
    {
        var inputs = new VoiceInputs();
        var dictation = new Input("dictation");
        var assistant = new Input("assistant");

        await inputs.TakeAsync(assistant);
        assistant.IsListening = true;
        await inputs.TakeAsync(dictation);
        dictation.IsListening = true;
        await inputs.TakeAsync(assistant);

        Assert.Equal(1, assistant.LetGo);
        Assert.Equal(1, dictation.LetGo);
        Assert.Same(assistant, inputs.Holder);
    }
}

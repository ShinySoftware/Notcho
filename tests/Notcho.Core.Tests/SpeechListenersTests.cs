using System.Globalization;
using Notcho.Services;
using Shiny;

namespace Notcho.Core.Tests;

/// <summary>
/// The one listening every feature shares: everyone in hears every phrase, the microphone starts once however many arrive
/// at once and stops with the last out, a failed start fails everyone waiting for it, the last out can hear its phrase to
/// the end, a slow listener holds nobody up, and the recognizer underneath can change without anyone's listening ending.
/// All over fake recognizers and microphones.
/// </summary>
public sealed class SpeechListenersTests
{
    static (SpeechListeners Listeners, FakeEars Ears, FakeRecognizer Recognizer) Platform()
    {
        var recognizer = new FakeRecognizer();
        var ears = new FakeEars(new SpeechEar(recognizer));
        return (FakeSpeech.Listeners(ears), ears, recognizer);
    }

    static (SpeechListeners Listeners, FakeEars Ears, FakeRecognizer Recognizer, FakeMicrophone Microphone, SpeechFeed Feed) Pumped()
    {
        var feed = new SpeechFeed();
        var recognizer = new FakeRecognizer(feed);
        var microphone = new FakeMicrophone();
        var ears = new FakeEars(new SpeechEar(recognizer, microphone, feed));
        return (FakeSpeech.Listeners(ears), ears, recognizer, microphone, feed);
    }

    [Fact]
    public async Task TwoListeners_BothHearEveryPhrase()
    {
        var (listeners, _, recognizer) = Platform();
        var captions = await listeners.ListenAsync();
        var prompter = await listeners.ListenAsync();
        var (a, readingA) = FakeSpeech.Read(captions);
        var (b, readingB) = FakeSpeech.Read(prompter);

        recognizer.Say("good mor", false);
        recognizer.Say("Good morning.", true);
        await FakeSpeech.Until(() => FakeSpeech.Words(a).Length == 2 && FakeSpeech.Words(b).Length == 2);

        Assert.Equal(["good mor", "Good morning."], FakeSpeech.Words(a));
        Assert.Equal(["good mor", "Good morning."], FakeSpeech.Words(b));
        Assert.Equal(1, recognizer.Starts);
        await captions.DisposeAsync();
        await prompter.DisposeAsync();
        await Task.WhenAll(readingA, readingB);
    }

    [Fact]
    public async Task ManyArrivingAtOnce_AskForAccessOnce_AndStartTheMicrophoneOnce()
    {
        var (listeners, ears, recognizer) = Platform();
        recognizer.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var entering = Enumerable.Range(0, 24).Select(_ => Task.Run(() => listeners.ListenAsync())).ToArray();
        await FakeSpeech.Until(() => recognizer.Starts == 1);
        recognizer.Hold.SetResult();
        var joined = await Task.WhenAll(entering);

        Assert.Equal(1, recognizer.Starts);
        Assert.Equal(1, ears.AccessAsks);
        Assert.Equal(24, listeners.Count);
        Assert.All(joined, j => Assert.True(j.IsListening));

        // Everyone leaving at once, from anywhere: the last out stops it, once.
        await Task.WhenAll(joined.Select(j => Task.Run(async () => await j.DisposeAsync())));
        Assert.False(listeners.IsListening);
        Assert.Equal(1, recognizer.Stops);
        Assert.False(recognizer.IsListening);
    }

    [Fact]
    public async Task AFailedStart_FailsEveryoneWaitingForIt_LeavesNothingOn_AndTheNextTriesAgain()
    {
        var (listeners, ears, recognizer, microphone, _) = Pumped();
        recognizer.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        recognizer.FailStart = new InvalidOperationException("No microphone");

        var entering = Enumerable.Range(0, 6).Select(_ => Task.Run(() => listeners.ListenAsync())).ToArray();
        await FakeSpeech.Until(() => recognizer.Starts == 1);
        // The rest arrive while it starts, and wait for it.
        await Task.Delay(50);
        recognizer.Hold.SetResult();

        foreach (var entry in entering)
            Assert.Equal("No microphone", (await Assert.ThrowsAsync<InvalidOperationException>(() => entry)).Message);
        Assert.Equal(1, recognizer.Starts);
        Assert.False(listeners.IsListening);
        Assert.False(microphone.IsCapturing);
        Assert.Equal(1, microphone.Stops);
        Assert.Equal(ears.StartedCount, ears.StoppedCount);

        // Whoever comes next tries afresh.
        recognizer.Hold = null;
        recognizer.FailStart = null;
        var later = await listeners.ListenAsync();
        Assert.Equal(2, recognizer.Starts);
        Assert.True(later.IsListening);
        await later.DisposeAsync();
    }

    [Fact]
    public async Task NotAllowed_SaysSo_AndNothingStarts()
    {
        var (listeners, ears, recognizer) = Platform();
        ears.Access = AccessState.Denied;

        var refused = await Assert.ThrowsAsync<SpeechUnavailableException>(() => listeners.ListenAsync());

        Assert.Equal(AccessState.Denied, refused.Access);
        Assert.Equal(0, recognizer.Starts);
        Assert.False(listeners.IsListening);
    }

    [Fact]
    public async Task NothingToListenWith_IsASentence()
    {
        var (listeners, ears, _) = Platform();
        ears.Unavailable = new SpeechUnavailableException("Download a model");

        var refused = await Assert.ThrowsAsync<SpeechUnavailableException>(() => listeners.ListenAsync());

        Assert.Equal("Download a model", refused.Message);
        Assert.Null(refused.Access);
    }

    [Fact]
    public async Task OneLeaving_KeepsTheMicrophoneOn_TheLastOutStopsIt()
    {
        var (listeners, _, recognizer) = Platform();
        var changes = 0;
        listeners.ListeningChanged += (_, _) => Interlocked.Increment(ref changes);
        var dictation = await listeners.ListenAsync();
        var captions = await listeners.ListenAsync();
        var (heard, reading) = FakeSpeech.Read(captions);

        await dictation.DisposeAsync();
        Assert.True(listeners.IsListening);
        Assert.True(recognizer.IsListening);
        Assert.Equal(0, recognizer.Stops);
        Assert.False(dictation.IsListening);

        recognizer.Say("still captioned", true);
        await FakeSpeech.Until(() => FakeSpeech.Words(heard).Length == 1);

        await captions.DisposeAsync();
        await reading;
        Assert.False(listeners.IsListening);
        Assert.Equal(1, recognizer.Stops);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task TheLastOut_StoppingGracefully_HearsThePhraseToItsEnd()
    {
        var (listeners, _, recognizer) = Platform();
        var dictation = await listeners.ListenAsync();
        var (heard, reading) = FakeSpeech.Read(dictation);
        recognizer.Say("type this", false);
        recognizer.FinalOnStop = "Type this please.";

        await dictation.StopAsync();
        await reading;

        Assert.Equal("Type this please.", FakeSpeech.Words(heard).Last());
        Assert.False(recognizer.IsListening);
    }

    [Fact]
    public async Task TheLastOut_LeavingAtOnce_HearsNoMore()
    {
        var (listeners, _, recognizer) = Platform();
        var dictation = await listeners.ListenAsync();
        var (heard, reading) = FakeSpeech.Read(dictation);
        recognizer.FinalOnStop = "never heard";

        await dictation.DisposeAsync();
        await reading;

        Assert.DoesNotContain("never heard", FakeSpeech.Words(heard));
        Assert.Equal(1, recognizer.Stops);
    }

    [Fact]
    public async Task OneLeavingWhileOthersStay_WaitsForThePhraseItSawBegin()
    {
        var (listeners, _, recognizer) = Platform();
        var dictation = await listeners.ListenAsync();
        var captions = await listeners.ListenAsync();
        var (heard, reading) = FakeSpeech.Read(dictation);
        recognizer.Say("half a", false);
        await FakeSpeech.Until(() => FakeSpeech.Words(heard).Length == 1);

        var stopping = dictation.StopAsync();
        await Task.Delay(50);
        Assert.False(stopping.IsCompleted);
        recognizer.Say("Half a sentence.", true);
        await stopping;
        await reading;

        Assert.Equal(["half a", "Half a sentence."], FakeSpeech.Words(heard));
        Assert.True(recognizer.IsListening);
        Assert.Equal(0, recognizer.Stops);
        await captions.DisposeAsync();
    }

    [Fact]
    public async Task OneLeavingWhileOthersStay_WithNoPhraseUnderWay_LeavesAtOnce()
    {
        var (listeners, _, recognizer) = Platform();
        var dictation = await listeners.ListenAsync();
        var captions = await listeners.ListenAsync();
        recognizer.Say("Done.", true);

        var stopping = dictation.StopAsync();
        await stopping.WaitAsync(TimeSpan.FromMilliseconds(200));

        Assert.True(stopping.IsCompletedSuccessfully);
        Assert.True(recognizer.IsListening);
        await captions.DisposeAsync();
    }

    [Fact]
    public async Task OneLeavingWhileOthersStay_StillTalking_LeavesAfterTheGrace()
    {
        var (listeners, _, recognizer) = Platform();
        var dictation = await listeners.ListenAsync();
        var captions = await listeners.ListenAsync();
        var (heard, reading) = FakeSpeech.Read(dictation);
        recognizer.Say("and on and", false);
        await FakeSpeech.Until(() => FakeSpeech.Words(heard).Length == 1);

        await dictation.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        await reading;

        Assert.False(dictation.IsListening);
        Assert.True(captions.IsListening);
        await captions.DisposeAsync();
    }

    [Fact]
    public async Task TheEnumerationEnding_Leaves_ByBreakOrToken()
    {
        var (listeners, _, recognizer) = Platform();
        var first = await listeners.ListenAsync();
        var second = await listeners.ListenAsync();

        // A break after the first words.
        var breaking = Task.Run(async () =>
        {
            await foreach (var heard in first)
                break;
        });
        recognizer.Say("one", true);
        await breaking;
        Assert.False(first.IsListening);
        Assert.Equal(1, listeners.Count);

        // A token called off: the last out stops the microphone.
        using var cancel = new CancellationTokenSource();
        var (_, reading) = FakeSpeech.Read(second, cancel.Token);
        cancel.Cancel();
        await reading;
        await FakeSpeech.Until(() => !listeners.IsListening);
        Assert.Equal(1, recognizer.Stops);
    }

    [Fact]
    public async Task AnEnumerationIsReadOnce()
    {
        var (listeners, _, _) = Platform();
        var listening = await listeners.ListenAsync();
        _ = listening.GetAsyncEnumerator();

        Assert.Throws<InvalidOperationException>(() => listening.GetAsyncEnumerator());
        await listening.DisposeAsync();
    }

    [Fact]
    public async Task ASlowListener_NeverHoldsUpTheOthers()
    {
        var (listeners, _, recognizer) = Platform();
        var slow = await listeners.ListenAsync();
        var quick = await listeners.ListenAsync();
        var (heard, reading) = FakeSpeech.Read(quick);

        // The slow one never reads; the recognizer's thread never waits for it.
        var saying = Task.Run(() =>
        {
            for (var i = 0; i < 300; i++)
            {
                recognizer.Say($"phrase {i}", false);
                recognizer.Say($"Phrase {i}.", true);
            }
        });
        await saying.WaitAsync(TimeSpan.FromSeconds(5));
        // The one reading gets to the end (a reader as quick as can be still keeps up with a recognizer at this pace
        // only as far as its inbox allows: what it can't, it drops, never holding the recognizer up).
        await FakeSpeech.Until(() => FakeSpeech.Words(heard).LastOrDefault() == "Phrase 299.");

        Assert.True(slow.Inbox.Dropped > 0);
        var waiting = 0;
        while (slow.Inbox.TryRead(out _))
            waiting++;
        Assert.True(waiting <= SpeechInbox.Capacity);
        await slow.DisposeAsync();
        await quick.DisposeAsync();
        await reading;
    }

    [Fact]
    public void TheInbox_APartialReplacesTheOneWaiting_AndPartialsGoBeforeFinals()
    {
        var inbox = new SpeechInbox();
        inbox.Write(SpeechHeard.Words("he", false));
        inbox.Write(SpeechHeard.Words("hello", false));
        inbox.Write(SpeechHeard.Words("Hello.", true));
        Assert.True(inbox.TryRead(out var first));
        Assert.Equal("hello", first.Text);
        Assert.True(inbox.TryRead(out var second));
        Assert.Equal("Hello.", second.Text);

        // Full of finals with one partial among them: the partial goes first.
        inbox.Write(SpeechHeard.Words("Final 0.", true));
        inbox.Write(SpeechHeard.Words("part", false));
        for (var i = 1; i < SpeechInbox.Capacity - 1; i++)
            inbox.Write(SpeechHeard.Words($"Final {i}.", true));
        inbox.Write(SpeechHeard.Words("One more.", true));

        var left = new List<string>();
        while (inbox.TryRead(out var heard))
            left.Add(heard.Text);
        Assert.Equal(SpeechInbox.Capacity, left.Count);
        Assert.DoesNotContain("part", left);
        Assert.Equal("Final 0.", left[0]);
        Assert.Equal("One more.", left[^1]);
    }

    [Fact]
    public async Task APassingProblem_IsHeard_AndListeningGoesOn()
    {
        var (listeners, _, recognizer) = Platform();
        var captions = await listeners.ListenAsync();
        var (heard, reading) = FakeSpeech.Read(captions);

        recognizer.Trouble("Network hiccup");
        recognizer.Say("Still here.", true);
        await FakeSpeech.Until(() => FakeSpeech.Words(heard).Length == 1);

        lock (heard)
            Assert.Contains(heard, h => h.Error?.Message == "Network hiccup" && !h.IsFatal);
        Assert.True(captions.IsListening);
        await captions.DisposeAsync();
        await reading;
    }

    [Fact]
    public async Task ARecognizerThatStopsByItself_IsStartedAgain_WithoutAnyoneNoticing()
    {
        var (listeners, _, recognizer) = Platform();
        var captions = await listeners.ListenAsync();
        var (heard, reading) = FakeSpeech.Read(captions);
        // Long enough that it isn't a quick end.
        await Task.Delay(600);

        recognizer.Die("Session ended");
        await FakeSpeech.Until(() => recognizer.Starts == 2 && recognizer.IsListening);
        recognizer.Say("Carrying on.", true);
        await FakeSpeech.Until(() => FakeSpeech.Words(heard).Contains("Carrying on."));

        Assert.True(captions.IsListening);
        await captions.DisposeAsync();
        await reading;
    }

    [Fact]
    public async Task ARecognizerThatKeepsStopping_EndsEveryonesListening_WithAFatalProblem()
    {
        var (listeners, _, recognizer) = Platform();
        var captions = await listeners.ListenAsync();
        var prompter = await listeners.ListenAsync();
        var (a, readingA) = FakeSpeech.Read(captions);
        var (b, readingB) = FakeSpeech.Read(prompter);

        for (var i = 0; i < SpeechListeners.MostQuickEnds; i++)
        {
            var starts = recognizer.Starts;
            await FakeSpeech.Until(() => recognizer.IsListening);
            recognizer.Die("Dictation is off");
            if (i < SpeechListeners.MostQuickEnds - 1)
                await FakeSpeech.Until(() => recognizer.Starts > starts);
        }
        await Task.WhenAll(readingA, readingB).WaitAsync(TimeSpan.FromSeconds(3));

        lock (a)
            Assert.True(a[^1].IsFatal);
        lock (b)
            Assert.True(b[^1].IsFatal);
        Assert.Equal("Dictation is off", a[^1].Error?.Message);
        Assert.False(listeners.IsListening);
        Assert.False(captions.IsListening);
        Assert.False(recognizer.IsListening);
    }

    [Fact]
    public async Task AnotherEngine_RestartsUnderneath_AndEveryoneGoesOnHearing()
    {
        var (listeners, ears, first) = Platform();
        var captions = await listeners.ListenAsync();
        var prompter = await listeners.ListenAsync();
        var (a, readingA) = FakeSpeech.Read(captions);
        var (b, readingB) = FakeSpeech.Read(prompter);
        first.FinalOnStop = "Said to the old one.";

        var second = new FakeRecognizer();
        ears.Ear = new SpeechEar(second);
        await listeners.RestartAsync();
        second.Say("Said to the new one.", true);
        await FakeSpeech.Until(() => FakeSpeech.Words(a).Length == 2 && FakeSpeech.Words(b).Length == 2);

        Assert.Equal(["Said to the old one.", "Said to the new one."], FakeSpeech.Words(a));
        Assert.Equal(["Said to the old one.", "Said to the new one."], FakeSpeech.Words(b));
        Assert.False(first.IsListening);
        Assert.True(second.IsListening);
        Assert.True(captions.IsListening && prompter.IsListening);
        await captions.DisposeAsync();
        await prompter.DisposeAsync();
        await Task.WhenAll(readingA, readingB);
        Assert.Equal(1, second.Stops);
    }

    [Fact]
    public async Task RestartingWithNobodyListening_StartsNothing()
    {
        var (listeners, _, recognizer) = Platform();
        await listeners.RestartAsync();
        Assert.Equal(0, recognizer.Starts);
    }

    [Fact]
    public async Task APhoneAttached_IsHeardByEveryone_ThenTheComputerAgainWhenItGoes()
    {
        var feed = new SpeechFeed();
        var recognizer = new FakeRecognizer(feed);
        var computer = new FakeMicrophone();
        var phone = new FakeMicrophone();
        var ears = new FakeEars(new SpeechEar(recognizer, computer, feed));
        var listeners = FakeSpeech.Listeners(ears);
        long dictated = 0;
        var captions = await listeners.ListenAsync();
        var dictation = await listeners.ListenAsync(new SpeechListenOptions { Words = false, Audio = audio => Interlocked.Add(ref dictated, audio.Length) });
        var (heard, reading) = FakeSpeech.Read(captions);

        computer.Write(new byte[3200]);
        await FakeSpeech.Until(() => Interlocked.Read(ref dictated) == 3200);

        // A phone attached: heard instead.
        ears.Ear = new SpeechEar(recognizer, phone, feed);
        await listeners.RestartAsync();
        Assert.False(computer.IsCapturing);
        Assert.True(phone.IsCapturing);
        phone.Write(new byte[6400]);
        await FakeSpeech.Until(() => Interlocked.Read(ref dictated) == 9600);
        recognizer.Say("From the phone.", true);

        // The phone let go of: its stream ends, and the listening goes back to the computer by itself.
        ears.Ear = new SpeechEar(recognizer, computer, feed);
        phone.End();
        await FakeSpeech.Until(() => computer.IsCapturing && recognizer.IsListening);
        computer.Write(new byte[320]);
        await FakeSpeech.Until(() => Interlocked.Read(ref dictated) == 9920);

        Assert.Equal(2, computer.Starts);
        Assert.Equal(1, phone.Starts);
        Assert.Contains("From the phone.", FakeSpeech.Words(heard));
        Assert.True(captions.IsListening && dictation.IsListening);
        await dictation.DisposeAsync();
        await captions.DisposeAsync();
        await reading;
        Assert.False(computer.IsCapturing);
    }

    [Fact]
    public async Task TheAudioAlone_LeavesTheRecognizerOff_UntilSomeoneWantsWords()
    {
        var (listeners, _, recognizer, microphone, _) = Pumped();
        var kept = new MemoryStream();
        var dictation = await listeners.ListenAsync(new SpeechListenOptions
        {
            Words = false,
            Audio = audio =>
            {
                lock (kept)
                    kept.Write(audio.Span);
            }
        });
        Assert.Equal(0, recognizer.Starts);
        microphone.Write(Enumerable.Repeat((byte)1, 640).ToArray());
        await FakeSpeech.Until(() => kept.Length == 640);

        // Captions want words: started again with the recognizer, the audio carrying on for Dictation.
        var captions = await listeners.ListenAsync();
        Assert.Equal(1, recognizer.Starts);
        Assert.True(listeners.Running?.Words);
        microphone.Write(Enumerable.Repeat((byte)2, 640).ToArray());
        await FakeSpeech.Until(() => kept.Length == 1280 && recognizer.Read == 640);

        await dictation.DisposeAsync();
        await captions.DisposeAsync();
    }

    [Fact]
    public async Task TheLastOut_HearsTheAudioAndThePhraseFedToTheRecognizer()
    {
        var (listeners, _, recognizer, microphone, _) = Pumped();
        var dictation = await listeners.ListenAsync();
        var (heard, reading) = FakeSpeech.Read(dictation);
        recognizer.FinalOnStop = "The whole phrase.";
        microphone.Write(new byte[3200]);
        await FakeSpeech.Until(() => recognizer.Read == 3200);

        await dictation.StopAsync();
        await reading;

        Assert.Equal(["The whole phrase."], FakeSpeech.Words(heard));
        Assert.False(microphone.IsCapturing);
        Assert.False(recognizer.IsListening);
    }

    [Fact]
    public async Task AJoinerNeedingMore_RestartsUnderneath_LeavingOnlyForTheLanguage()
    {
        var (listeners, _, recognizer) = Platform();
        var prompter = await listeners.ListenAsync(new SpeechListenOptions { SilenceTimeout = TimeSpan.FromSeconds(4) });
        Assert.Equal(TimeSpan.FromSeconds(4), recognizer.Options?.SilenceTimeout);

        // A shorter pause: started again with it.
        var captions = await listeners.ListenAsync(new SpeechListenOptions { SilenceTimeout = TimeSpan.FromSeconds(1.2), PreferOnDevice = true });
        Assert.Equal(2, recognizer.Starts);
        Assert.Equal(TimeSpan.FromSeconds(1.2), recognizer.Options?.SilenceTimeout);
        Assert.True(recognizer.Options?.PreferOnDevice);

        // Nothing new: joined as it is.
        var dictation = await listeners.ListenAsync();
        Assert.Equal(2, recognizer.Starts);
        await dictation.DisposeAsync();
        Assert.Equal(2, recognizer.Starts);

        // Another language, then back to the computer's own once it leaves.
        var translation = await listeners.ListenAsync(new SpeechListenOptions { Culture = CultureInfo.GetCultureInfo("fr-FR") });
        Assert.Equal(3, recognizer.Starts);
        Assert.Equal("fr-FR", recognizer.Options?.Culture?.Name);
        await translation.DisposeAsync();
        Assert.Equal(4, recognizer.Starts);
        Assert.Null(recognizer.Options?.Culture);

        // The captions leaving gives back nothing else: the shorter pause stays until it stops.
        await captions.DisposeAsync();
        Assert.Equal(4, recognizer.Starts);
        Assert.True(prompter.IsListening);
        await prompter.DisposeAsync();
    }

    [Fact]
    public void Options_CombineToGiveEveryoneWhatTheyAsked()
    {
        var combined = SpeechSessionOptions.Combine(
        [
            new SpeechListenOptions { SilenceTimeout = TimeSpan.FromSeconds(4), PreferOnDevice = true, Unprocessed = true },
            new SpeechListenOptions { SilenceTimeout = TimeSpan.FromSeconds(2), EchoCancellation = true },
            new SpeechListenOptions { Words = false, Culture = CultureInfo.GetCultureInfo("es-ES") },
            new SpeechListenOptions()
        ]);

        Assert.True(combined.Words);
        Assert.Equal("es-ES", combined.Culture);
        Assert.True(combined.PreferOnDevice);
        Assert.Equal(TimeSpan.FromSeconds(2), combined.SilenceTimeout);
        Assert.True(combined.EchoCancellation);
        Assert.False(combined.Unprocessed);
        Assert.True(combined.Processing?.EchoCancellation);

        var alone = SpeechSessionOptions.Combine([new SpeechListenOptions { Words = false, Unprocessed = true }]);
        Assert.False(alone.Words);
        Assert.True(alone.Unprocessed);
        Assert.Equal(SpeechSessionOptions.DefaultSilence, alone.SilenceTimeout);
        Assert.Equal(Shiny.Audio.AudioProcessingOptions.None, alone.Processing);
    }

    [Fact]
    public void Options_RestartOnlyForWhatTheRunningSessionDoesntGive()
    {
        var running = new SpeechSessionOptions(true, null, true, TimeSpan.FromSeconds(2), false, false);

        Assert.False(SpeechSessionOptions.NeedsRestart(running, running with { SilenceTimeout = TimeSpan.FromSeconds(4) }, joining: true));
        Assert.False(SpeechSessionOptions.NeedsRestart(running, running with { Words = false, PreferOnDevice = false }, joining: true));
        Assert.True(SpeechSessionOptions.NeedsRestart(running, running with { SilenceTimeout = TimeSpan.FromSeconds(1) }, joining: true));
        Assert.True(SpeechSessionOptions.NeedsRestart(running, running with { EchoCancellation = true }, joining: true));
        Assert.True(SpeechSessionOptions.NeedsRestart(running with { Words = false }, running, joining: true));
        Assert.True(SpeechSessionOptions.NeedsRestart(running with { Unprocessed = true }, running, joining: true));
        Assert.True(SpeechSessionOptions.NeedsRestart(running, running with { Culture = "fr-FR" }, joining: true));

        // Leaving: only the language is put back.
        Assert.False(SpeechSessionOptions.NeedsRestart(running, running with { SilenceTimeout = TimeSpan.FromSeconds(4), PreferOnDevice = false }, joining: false));
        Assert.True(SpeechSessionOptions.NeedsRestart(running with { Culture = "fr-FR" }, running, joining: false));
    }

    [Fact]
    public async Task TheLevel_ComesFromTheMicrophone_WhileListening()
    {
        var (listeners, _, recognizer) = Platform();
        double level = -1;
        listeners.LevelChanged += (_, l) => level = l;
        var captions = await listeners.ListenAsync();

        recognizer.Level(0.7);
        Assert.Equal(0.7, level);

        await captions.DisposeAsync();
        Assert.Equal(0, level);
        recognizer.Level(0.9);
        Assert.Equal(0, level);
    }

    [Fact]
    public async Task ARecognizerThatNeverStops_DoesntHoldTheLastOneLeaving()
    {
        var (listeners, _, recognizer) = Platform();
        recognizer.StopHangs = true;
        var dictation = await listeners.ListenAsync();

        await dictation.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(listeners.IsListening);
        Assert.Equal(1, recognizer.Stops);
    }
}

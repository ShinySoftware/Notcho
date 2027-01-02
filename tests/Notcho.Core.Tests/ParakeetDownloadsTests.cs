using Notcho.Services;
using Shiny.Speech.Parakeet;

namespace Notcho.Core.Tests;

public class ParakeetDownloadsTests
{
    static readonly ParakeetModelInfo English = ParakeetModels.TdtV2English;

    [Fact]
    public void Identifier_RoundTrips_ForEveryFileOfEveryModel()
    {
        foreach (var model in ParakeetModels.All)
        {
            foreach (var file in model.Files)
            {
                var target = ParakeetDownloadText.FromIdentifier(ParakeetDownloadText.Identifier(model, file));
                Assert.Equal((model, file), target);
            }
        }
    }

    [Fact]
    public void Identifier_IgnoresWhisperAndUnknownDownloads()
    {
        Assert.Null(ParakeetDownloadText.FromIdentifier("whisper-ggml-base.en.bin"));
        Assert.Null(ParakeetDownloadText.FromIdentifier("parakeet-NotAModel/encoder.int8.onnx"));
        Assert.Null(ParakeetDownloadText.FromIdentifier("parakeet-TdtV2English/not-a-file.onnx"));
        Assert.Null(ParakeetDownloadText.FromIdentifier("parakeet-TdtV2English"));
        // Whisper's own parser doesn't take Parakeet's either, so the shared delegate routes each to one owner.
        Assert.Null(SpeechModelText.FromIdentifier(ParakeetDownloadText.Identifier(English, English.Files[0])));
    }

    [Fact]
    public void PartialPath_IsBesideTheFile_AndNotTheFile()
    {
        var file = English.Files[0];
        var folder = Path.Combine(Path.GetTempPath(), "models", "v2");
        var partial = ParakeetDownloadText.PartialPath(folder, file);

        Assert.Equal(Path.TrimEndingDirectorySeparator(folder), Path.GetDirectoryName(partial));
        Assert.StartsWith(file.Name + ".", Path.GetFileName(partial));
        Assert.EndsWith(".tmp", partial);
    }

    [Fact]
    public void Combine_ShowsTheBusiestFile()
    {
        Assert.Equal(ModelDownloadState.Downloading, ParakeetDownloadText.Combine([ModelDownloadState.Queued, ModelDownloadState.Downloading, ModelDownloadState.Verifying]));
        Assert.Equal(ModelDownloadState.Queued, ParakeetDownloadText.Combine([ModelDownloadState.Queued, ModelDownloadState.Verifying]));
        Assert.Equal(ModelDownloadState.WaitingForNetwork, ParakeetDownloadText.Combine([ModelDownloadState.WaitingForNetwork, ModelDownloadState.Paused]));
        Assert.Equal(ModelDownloadState.Verifying, ParakeetDownloadText.Combine([ModelDownloadState.Verifying]));
        Assert.Equal(ModelDownloadState.Queued, ParakeetDownloadText.Combine([]));
    }

    [Fact]
    public void EveryInFlightStateCountsAsInFlight()
    {
        foreach (var state in new[] { ModelDownloadState.Queued, ModelDownloadState.Downloading, ModelDownloadState.WaitingForNetwork, ModelDownloadState.WaitingForWifi, ModelDownloadState.Paused, ModelDownloadState.Verifying })
            Assert.True(new ParakeetDownload(English, state, 0.5).IsInFlight);
        foreach (var state in new[] { ModelDownloadState.NotDownloaded, ModelDownloadState.Downloaded, ModelDownloadState.Failed })
            Assert.False(new ParakeetDownload(English, state, 0).IsInFlight);
    }
}

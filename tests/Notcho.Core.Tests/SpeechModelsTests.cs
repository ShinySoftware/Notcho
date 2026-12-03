using System.Globalization;
using System.Net;
using Notcho.Services;
using Shiny.Net.Http;
using Shiny.Speech.Whisper;
using Whisper.net.Ggml;

namespace Notcho.Core.Tests;

public class SpeechModelsTests
{
    static WhisperModelInfo Model(GgmlType type, QuantizationType quantization = QuantizationType.NoQuantization)
        => WhisperModels.Find(type, quantization)!;

    static readonly WhisperModelInfo BaseEn = Model(GgmlType.BaseEn);

    [Fact]
    public void Engine_IsThePickedOne_WhereThereIsAPlatformRecognizer()
    {
        Assert.Equal(SpeechEngine.Platform, SpeechToText.Choose(hasPlatform: true, SpeechEngine.Platform));
        Assert.Equal(SpeechEngine.Whisper, SpeechToText.Choose(hasPlatform: true, SpeechEngine.Whisper));
    }

    [Fact]
    public void Engine_IsAlwaysWhisper_WithoutAPlatformRecognizer()
    {
        // Linux.
        Assert.Equal(SpeechEngine.Whisper, SpeechToText.Choose(hasPlatform: false, SpeechEngine.Platform));
        Assert.Equal(SpeechEngine.Whisper, SpeechToText.Choose(hasPlatform: false, SpeechEngine.Whisper));
    }

    [Fact]
    public void Identifier_RoundTrips_AndIgnoresOtherDownloads()
    {
        var id = SpeechModelText.Identifier(BaseEn);

        Assert.Equal("whisper-ggml-base.en.bin", id);
        Assert.Equal(BaseEn, SpeechModelText.FromIdentifier(id));
        Assert.Null(SpeechModelText.FromIdentifier("ggml-base.en.bin"));
        Assert.Null(SpeechModelText.FromIdentifier("whisper-not-a-model.bin"));
    }

    [Fact]
    public void PartialPath_IsALeftoverTheStoreRemovesWithTheModel()
    {
        var model = Path.Combine("/models", BaseEn.FileName);
        var partial = SpeechModelText.PartialPath(model);

        // WhisperModelStore.Delete clears "<file>.*.tmp" beside a model.
        Assert.StartsWith(model + ".", partial);
        Assert.EndsWith(".tmp", partial);
        Assert.NotEqual(model, partial);
    }

    [Fact]
    public void Choices_KeepDesktopModels()
    {
        var choices = SpeechModelText.Choices(WhisperModels.All);

        Assert.Contains(Model(GgmlType.Tiny), choices);
        Assert.Contains(Model(GgmlType.Base), choices);
        Assert.Contains(BaseEn, choices);
        Assert.Contains(Model(GgmlType.Base, QuantizationType.Q5_1), choices);
        Assert.Contains(Model(GgmlType.Small), choices);
        Assert.Contains(Model(GgmlType.Medium, QuantizationType.Q5_0), choices);
        Assert.Contains(Model(GgmlType.LargeV3Turbo), choices);
        Assert.Contains(Model(GgmlType.LargeV3Turbo, QuantizationType.Q5_0), choices);
    }

    [Fact]
    public void Choices_LeaveOutPiAndWorkstationModels()
    {
        var choices = SpeechModelText.Choices(WhisperModels.All);

        Assert.DoesNotContain(Model(GgmlType.Tiny, QuantizationType.Q5_1), choices);
        Assert.DoesNotContain(Model(GgmlType.TinyEn, QuantizationType.Q5_1), choices);
        Assert.DoesNotContain(Model(GgmlType.Medium), choices);
        Assert.DoesNotContain(Model(GgmlType.MediumEn), choices);
        Assert.DoesNotContain(choices, m => m.Type == GgmlType.LargeV3);
    }

    [Fact]
    public void Recommended_IsBase_EnglishOnlyForAnEnglishComputer()
    {
        Assert.Equal(BaseEn, SpeechModelText.Recommended(CultureInfo.GetCultureInfo("en-AU")));
        Assert.Equal(Model(GgmlType.Base), SpeechModelText.Recommended(CultureInfo.GetCultureInfo("fr-CA")));
    }

    [Fact]
    public void Selected_IsThePickedChoice_ElseTheRecommendedOne()
    {
        var choices = SpeechModelText.Choices(WhisperModels.All);
        var small = Model(GgmlType.Small);

        Assert.Equal(small, SpeechModelText.Selected(small.FileName, choices, BaseEn));
        Assert.Equal(small, SpeechModelText.Selected(small.FileName.ToUpperInvariant(), choices, BaseEn));
        Assert.Equal(BaseEn, SpeechModelText.Selected(null, choices, BaseEn));
        Assert.Equal(BaseEn, SpeechModelText.Selected("ggml-gone.bin", choices, BaseEn));
        // A model Settings doesn't offer (here, Large v3) isn't kept just because it was saved.
        Assert.Equal(BaseEn, SpeechModelText.Selected(Model(GgmlType.LargeV3).FileName, choices, BaseEn));
    }

    [Theory]
    [InlineData(HttpTransferState.Pending, ModelDownloadState.Queued)]
    [InlineData(HttpTransferState.Unknown, ModelDownloadState.Queued)]
    [InlineData(HttpTransferState.InProgress, ModelDownloadState.Downloading)]
    [InlineData(HttpTransferState.Paused, ModelDownloadState.Paused)]
    [InlineData(HttpTransferState.PausedByNoNetwork, ModelDownloadState.WaitingForNetwork)]
    [InlineData(HttpTransferState.PausedByCostedNetwork, ModelDownloadState.WaitingForWifi)]
    [InlineData(HttpTransferState.Completed, ModelDownloadState.Verifying)]
    [InlineData(HttpTransferState.Error, ModelDownloadState.Failed)]
    [InlineData(HttpTransferState.Canceled, ModelDownloadState.NotDownloaded)]
    public void Map_TransferStates(HttpTransferState transfer, ModelDownloadState expected)
        => Assert.Equal(expected, SpeechModelText.Map(transfer));

    [Fact]
    public void Download_FractionAndTimeLeft()
    {
        var download = new ModelDownload(BaseEn, ModelDownloadState.Downloading, 50_000_000, 150_000_000, 10_000_000);

        Assert.Equal(1 / 3d, download.Fraction, 3);
        Assert.Equal(TimeSpan.FromSeconds(10), download.TimeLeft);
        Assert.True(download.IsInFlight);
        Assert.True(download.CanPause);
    }

    [Fact]
    public void Download_HasNoTimeLeft_UnlessItsMoving()
    {
        Assert.Null(new ModelDownload(BaseEn, ModelDownloadState.Downloading, 1, 10, 0).TimeLeft);
        Assert.Null(new ModelDownload(BaseEn, ModelDownloadState.Paused, 1, 10, 5).TimeLeft);
    }

    [Theory]
    [InlineData(ModelDownloadState.Queued, true, true)]
    [InlineData(ModelDownloadState.Downloading, true, true)]
    [InlineData(ModelDownloadState.WaitingForNetwork, true, true)]
    [InlineData(ModelDownloadState.WaitingForWifi, true, true)]
    [InlineData(ModelDownloadState.Paused, true, false)]
    [InlineData(ModelDownloadState.Verifying, true, false)]
    [InlineData(ModelDownloadState.Downloaded, false, false)]
    [InlineData(ModelDownloadState.Failed, false, false)]
    [InlineData(ModelDownloadState.NotDownloaded, false, false)]
    public void Download_InFlightAndPausable(ModelDownloadState state, bool inFlight, bool canPause)
    {
        var download = new ModelDownload(BaseEn, state, 0, 10, 0);

        Assert.Equal(inFlight, download.IsInFlight);
        Assert.Equal(canPause, download.CanPause);
    }

    [Fact]
    public void Status_SaysHowFarAndHowFast()
    {
        var download = new ModelDownload(BaseEn, ModelDownloadState.Downloading, 62_000_000, 148_000_000, 4_200_000);

        Assert.Equal("62 MB of 148 MB · 4.2 MB/s · 30 sec left", SpeechModelText.Status(download));
    }

    [Fact]
    public void Status_ForEachState()
    {
        ModelDownload At(ModelDownloadState state, string? problem = null) => new(BaseEn, state, 62_000_000, 148_000_000, 0, problem);

        Assert.Equal("Waiting to start", SpeechModelText.Status(At(ModelDownloadState.Queued)));
        Assert.Equal("62 MB of 148 MB", SpeechModelText.Status(At(ModelDownloadState.Downloading)));
        Assert.Equal("Paused at 62 MB of 148 MB", SpeechModelText.Status(At(ModelDownloadState.Paused)));
        Assert.Equal("Waiting for the network · 62 MB of 148 MB", SpeechModelText.Status(At(ModelDownloadState.WaitingForNetwork)));
        Assert.Equal("Waiting for Wi-Fi · 62 MB of 148 MB", SpeechModelText.Status(At(ModelDownloadState.WaitingForWifi)));
        Assert.Equal("Verifying…", SpeechModelText.Status(At(ModelDownloadState.Verifying)));
        Assert.Equal("Downloaded", SpeechModelText.Status(At(ModelDownloadState.Downloaded)));
        Assert.Equal("Not downloaded", SpeechModelText.Status(At(ModelDownloadState.NotDownloaded)));
        Assert.Equal("Bad.", SpeechModelText.Status(At(ModelDownloadState.Failed, "Bad.")));
    }

    [Fact]
    public void Glance_NamesTheModelAndItsProgress()
    {
        var download = new ModelDownload(Model(GgmlType.Base), ModelDownloadState.Downloading, 62_000_000, 148_000_000, 1_000_000);

        Assert.Equal("Downloading Whisper Base · 42% · 2 min left", SpeechModelText.Glance(download));
        Assert.Equal("Verifying Whisper Base…", SpeechModelText.Glance(download with { State = ModelDownloadState.Verifying }));
        Assert.Equal("Downloading Whisper Base · paused at 42%", SpeechModelText.Glance(download with { State = ModelDownloadState.Paused }));
    }

    [Theory]
    [InlineData(4, "a few seconds left")]
    [InlineData(31, "40 sec left")]
    [InlineData(61, "2 min left")]
    [InlineData(3600, "1 hr left")]
    [InlineData(3900, "1 hr 5 min left")]
    public void TimeLeft_RoundsTheWayAPersonSaysIt(int seconds, string expected)
        => Assert.Equal(expected, SpeechModelText.TimeLeft(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Sizes_InTheCatalogsUnits()
    {
        Assert.Equal("148 MB", SpeechModelText.Bytes(147_964_211));
        Assert.Equal("1.6 GB", SpeechModelText.Bytes(1_624_555_275));
        Assert.Equal("4.2 MB/s", SpeechModelText.Speed(4_200_000));
        Assert.Equal("640 KB/s", SpeechModelText.Speed(640_000));
    }

    [Fact]
    public void FileProblem_OnlyForAFileThatIsntTheModel()
    {
        Assert.Null(SpeechModelText.FileProblem(WhisperModelFileState.Ready, 10, 10));
        Assert.NotNull(SpeechModelText.FileProblem(WhisperModelFileState.Missing, 0, 10));
        Assert.Contains("62 MB of 148 MB", SpeechModelText.FileProblem(WhisperModelFileState.WrongSize, 62_000_000, 148_000_000));
        Assert.NotNull(SpeechModelText.FileProblem(WhisperModelFileState.NotAModel, 10, 10));
    }

    [Fact]
    public void Explain_GivesTheServersAnswer()
    {
        Assert.Contains("404", SpeechModelText.Explain(new HttpRequestException("x", null, HttpStatusCode.NotFound)));
        Assert.Contains("connection", SpeechModelText.Explain(new HttpRequestException("x")));
        Assert.Equal("Disk full", SpeechModelText.Explain(new IOException("Disk full")));
    }
}

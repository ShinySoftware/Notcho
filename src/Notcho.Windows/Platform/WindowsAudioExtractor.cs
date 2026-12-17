using Shiny;
using Notcho.Platform;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Notcho.Windows;

/// <summary>
/// A recording's sound through Media Foundation's transcoder, which reads what Windows plays itself (MP3, AAC and M4A,
/// WAV, FLAC, WMA, MP4, MOV, AVI, WMV, MKV; WebM and Ogg with the Web Media Extensions every Windows 10 and 11 has):
/// a WAV profile at 16 kHz mono 16-bit, so the video is left behind and the sound resampled as it's written.
/// What it can't read is <see cref="NotSupportedException"/>.
/// </summary>
[Singleton]
sealed class WindowsAudioExtractor : IAudioExtractor
{
    /// <summary>MF_E_UNSUPPORTED_BYTESTREAM_TYPE: no source on this PC opens the file's kind.</summary>
    const int UnsupportedByteStream = unchecked((int)0xC00D36C4);

    public bool IsAvailable => true;

    public async Task ExtractAsync(string input, string wav, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var source = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(input));
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(Path.GetFullPath(wav))!);
        var target = await folder.CreateFileAsync(Path.GetFileName(wav), CreationCollisionOption.ReplaceExisting);

        var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
        profile.Audio = AudioEncodingProperties.CreatePcm(16000, 1, 16);
        profile.Video = null;

        var transcoder = new MediaTranscoder();
        try
        {
            var prepared = await transcoder.PrepareFileTranscodeAsync(source, target, profile);
            if (!prepared.CanTranscode)
            {
                throw prepared.FailureReason == TranscodeFailureReason.CodecNotFound
                    ? new NotSupportedException(Path.GetExtension(input))
                    : new InvalidOperationException($"Windows can't read it ({prepared.FailureReason}).");
            }
            var operation = prepared.TranscodeAsync();
            if (progress != null)
                operation.Progress = (_, percent) => progress.Report(Math.Clamp(percent / 100, 0, 1));
            await operation.AsTask(cancellationToken);
        }
        catch (Exception ex) when (ex.HResult == UnsupportedByteStream)
        {
            await target.DeleteAsync();
            throw new NotSupportedException(Path.GetExtension(input), ex);
        }
        catch
        {
            await target.DeleteAsync();
            throw;
        }
    }
}

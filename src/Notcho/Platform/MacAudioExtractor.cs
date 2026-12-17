using AudioToolbox;
using AVFoundation;
using Foundation;
using Shiny;
using Shiny.Audio;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// A recording's sound through AVFoundation, which reads what the Mac plays itself (MP3, AAC and M4A, WAV, AIFF, FLAC,
/// MP4, MOV and M4V): every audio track mixed and resampled by an <see cref="AVAssetReaderAudioMixOutput"/> to 16 kHz mono
/// 16-bit samples, written as they come. Matroska, WebM, Ogg and the rest it can't open are <see cref="NotSupportedException"/>.
/// </summary>
[Singleton]
sealed class MacAudioExtractor : IAudioExtractor
{
    const int SampleRate = 16000;

    public bool IsAvailable => true;

    public Task ExtractAsync(string input, string wav, IProgress<double>? progress, CancellationToken cancellationToken)
        => Task.Run(() => Extract(input, wav, progress, cancellationToken), cancellationToken);

    static void Extract(string input, string wav, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using var asset = AVUrlAsset.Create(NSUrl.FromFilename(input));
        if (!asset.Readable)
            throw new NotSupportedException(Path.GetExtension(input));
        var tracks = asset.GetTracks(AVMediaTypes.Audio);
        if (tracks.Length == 0)
            throw new InvalidOperationException("There's no sound in it.");

        using var reader = AVAssetReader.FromAsset(asset, out var readerError)
            ?? throw new InvalidOperationException(readerError?.LocalizedDescription ?? "AVFoundation can't read it.");
        var output = new AVAssetReaderAudioMixOutput(tracks, new AudioSettings
        {
            Format = AudioFormatType.LinearPCM,
            SampleRate = SampleRate,
            NumberChannels = 1,
            LinearPcmBitDepth = 16,
            LinearPcmFloat = false,
            LinearPcmBigEndian = false,
            LinearPcmNonInterleaved = false
        });
        output.AlwaysCopiesSampleData = false;
        reader.AddOutput(output);
        if (!reader.StartReading())
            throw new InvalidOperationException(reader.Error?.LocalizedDescription ?? "AVFoundation can't read it.");

        var total = asset.Duration.Seconds;
        var buffer = Array.Empty<byte>();
        var lastReport = -1.0;
        try
        {
            using var file = File.Create(wav);
            using var writer = new WavWriter(file, SampleRate, 1, 16, leaveOpen: true);
            var reading = true;
            while (reading)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // A pool per buffer: this thread has none of its own, and an hour's sound is thousands of them.
                using (new NSAutoreleasePool())
                {
                    using var sample = output.CopyNextSampleBuffer();
                    using var block = sample?.GetDataBuffer();
                    if (sample == null || block == null)
                    {
                        reading = false;
                    }
                    else
                    {
                        var length = (int)block.DataLength;
                        if (buffer.Length < length)
                            buffer = new byte[length];
                        unsafe
                        {
                            fixed (byte* to = buffer)
                                block.CopyDataBytes(0, (nuint)length, (IntPtr)to);
                        }
                        writer.Write(buffer.AsSpan(0, length));
                        var at = total > 0 ? Math.Clamp(sample.PresentationTimeStamp.Seconds / total, 0, 1) : 0;
                        if (progress != null && at - lastReport >= 0.01)
                        {
                            lastReport = at;
                            progress.Report(at);
                        }
                    }
                }
            }
            if (reader.Status == AVAssetReaderStatus.Failed)
                throw new InvalidOperationException(reader.Error?.LocalizedDescription ?? "AVFoundation stopped reading it.");
            writer.Finish();
        }
        catch
        {
            reader.CancelReading();
            File.Delete(wav);
            throw;
        }
    }
}

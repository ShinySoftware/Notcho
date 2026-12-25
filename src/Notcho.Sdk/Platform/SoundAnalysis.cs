namespace Notcho.Platform;

/// <summary>
/// What the computer's sound is doing at a moment, as <see cref="SoundAnalyser"/> worked it out: what the Now Playing
/// tab draws and what the lights follow. Every level is from 0 to 1, against how loud the music has been lately, so a
/// quiet song moves as much as a loud one.
/// </summary>
/// <param name="Bands">Loudness from the lowest notes to the highest, each band a span of notes (log spaced).</param>
/// <param name="Wave">The newest stretch of the sound itself, -1 to 1, evenly spaced, for a waveform.</param>
/// <param name="Level">How loud it is overall.</param>
/// <param name="Bass">How loud the low end (the kick, the bass line) is, what a beat is heard in.</param>
/// <param name="Beats">How many beats have been heard since the capture started: a reader compares it with the last it saw.</param>
/// <param name="Number">How many frames have been worked out, so a reader can tell a new one.</param>
public sealed record SoundFrame(float[] Bands, float[] Wave, float Level, float Bass, long Beats, long Number)
{
    /// <summary>Nothing heard: no bands, a flat line.</summary>
    public static SoundFrame Silence { get; } = new([], [], 0, 0, 0, 0);

    /// <summary>Whether anything is being heard: false while the computer is quiet or the capture hasn't started.</summary>
    public bool IsSounding => this.Level > SoundAnalyser.Quiet;
}

/// <summary>
/// Turns samples into <see cref="SoundFrame"/>s: a Hann-windowed FFT every half window, grouped into log-spaced bands,
/// scaled by a gain that follows how loud the music has been lately, rising at once and falling slowly (so a loud chorus
/// doesn't leave the verse flat for long), and a beat wherever the low end jumps well above its last second's average.
/// No clock: time is counted in frames, so tests feed it made-up sound and get the same answer every time.
/// </summary>
public sealed class SoundAnalyser
{
    /// <summary>The window, in samples: about 43 ms at 48 kHz, enough to tell bass notes apart.</summary>
    public const int WindowSize = 2048;

    /// <summary>A frame every half window: about 47 a second at 48 kHz.</summary>
    public const int Hop = WindowSize / 2;

    /// <summary>The bands' range, in hertz: from a kick drum's thump to the top of most music.</summary>
    public const double LowestHz = 40;
    public const double HighestHz = 16_000;

    /// <summary>The low end a beat is heard in, in hertz.</summary>
    public const double BassTopHz = 150;

    /// <summary>A level under this is the computer being quiet.</summary>
    public const float Quiet = 0.02f;

    /// <summary>Samples in a frame's waveform.</summary>
    public const int WavePoints = 96;

    /// <summary>The shortest gap between beats, in seconds: 214 beats a minute.</summary>
    const double BeatGapSeconds = 0.28;

    /// <summary>How far over its recent average the low end has to jump to be a beat.</summary>
    const double BeatJump = 1.35;

    /// <summary>A sample under this (RMS) is silence: nothing is learnt from it.</summary>
    const float SilentRms = 0.0005f;

    /// <summary>How much of the gain is kept each frame as it falls: about half in two seconds.</summary>
    const float GainFall = 0.993f;

    /// <summary>How much of a band's last height is kept as it falls, so bars drop smoothly rather than flicker.</summary>
    const float BandFall = 0.82f;

    /// <summary>The newest window of samples, written round and round; <see cref="window"/> is it in order, at each frame.</summary>
    readonly float[] ring = new float[WindowSize];
    readonly float[] window = new float[WindowSize];
    readonly float[] hann = new float[WindowSize];
    readonly float[] real = new float[WindowSize];
    readonly float[] imaginary = new float[WindowSize];
    readonly (int From, int To)[] bandBins;
    readonly int bassTop;
    readonly float[] bands;
    /// <summary>Each band's loudness this frame, tilted.</summary>
    readonly float[] heard;
    /// <summary>
    /// What each band is weighed by: the square root of its middle note's pitch, which flattens music's slope (about
    /// 3 dB less an octave up), so the treble moves as well as the bass.
    /// </summary>
    readonly float[] tilt;
    readonly double[] bassHistory;
    readonly int beatGapFrames;
    int filled;
    int writeAt;
    int sinceHop;
    int historyAt;
    int historyCount;
    long lastBeat = long.MinValue / 2;
    long beats;
    long number;
    float bandGain = SilentRms;
    float levelGain = SilentRms;
    float waveGain = SilentRms;
    float bassLevel;

    public SoundAnalyser(int sampleRate, int bandCount = 24)
    {
        this.SampleRate = sampleRate;
        this.BandCount = bandCount;
        for (var i = 0; i < WindowSize; i++)
            this.hann[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (WindowSize - 1)));
        this.bandBins = BandBins(sampleRate, bandCount);
        this.bassTop = Math.Max(2, Bin(BassTopHz, sampleRate));
        this.bands = new float[bandCount];
        this.heard = new float[bandCount];
        this.tilt = this.bandBins.Select(b => (float)Math.Sqrt((b.From + b.To) / 2.0 * sampleRate / WindowSize / 1000)).ToArray();
        var framesASecond = (double)sampleRate / Hop;
        this.bassHistory = new double[Math.Max(4, (int)Math.Round(framesASecond))];
        this.beatGapFrames = (int)Math.Ceiling(BeatGapSeconds * framesASecond);
    }

    public int SampleRate { get; }

    public int BandCount { get; }

    /// <summary>The newest frame; <see cref="SoundFrame.Silence"/> before the first window has filled.</summary>
    public SoundFrame Latest { get; private set; } = SoundFrame.Silence;

    /// <summary>Takes in samples, working out a frame at each hop; how many frames it worked out.</summary>
    public int Feed(ReadOnlySpan<float> samples)
    {
        var made = 0;
        foreach (var sample in samples)
        {
            this.ring[this.writeAt] = sample;
            this.writeAt = (this.writeAt + 1) % WindowSize;
            this.filled = Math.Min(this.filled + 1, WindowSize);
            this.sinceHop++;
            if (this.filled == WindowSize && this.sinceHop >= Hop)
            {
                this.sinceHop = 0;
                this.Analyse();
                made++;
            }
        }
        return made;
    }

    void Analyse()
    {
        // The oldest sample is where the next will be written.
        Array.Copy(this.ring, this.writeAt, this.window, 0, WindowSize - this.writeAt);
        Array.Copy(this.ring, 0, this.window, WindowSize - this.writeAt, this.writeAt);
        double squares = 0;
        for (var i = 0; i < WindowSize; i++)
        {
            squares += this.window[i] * this.window[i];
            this.real[i] = this.window[i] * this.hann[i];
            this.imaginary[i] = 0;
        }
        var rms = (float)Math.Sqrt(squares / WindowSize);
        var silent = rms < SilentRms;
        Fft(this.real, this.imaginary);

        // Bands: each the loudest bin in its span (so a single note shows as strongly as a chord), tilted up with pitch
        // (music has far more energy low down), all against one gain, so a band is only as high as it is loud.
        var loudestBand = 0f;
        for (var b = 0; b < this.BandCount; b++)
        {
            var (from, to) = this.bandBins[b];
            var loudest = 0f;
            for (var k = from; k <= to; k++)
                loudest = Math.Max(loudest, Magnitude(k));
            this.heard[b] = loudest * this.tilt[b];
            loudestBand = Math.Max(loudestBand, this.heard[b]);
        }
        this.bandGain = Follow(this.bandGain, loudestBand, silent);
        for (var b = 0; b < this.BandCount; b++)
        {
            var height = silent ? 0 : Math.Clamp((float)Math.Sqrt(this.heard[b] / this.bandGain), 0, 1);
            this.bands[b] = Math.Max(height, this.bands[b] * BandFall);
        }

        // The low end, and a beat where it jumps over the last second's average.
        double bass = 0;
        for (var k = 1; k <= this.bassTop; k++)
        {
            var m = Magnitude(k);
            bass += m * m;
        }
        var average = this.historyCount == 0 ? 0 : this.bassHistory.Take(this.historyCount).Average();
        var isBeat = !silent
            && this.historyCount >= this.bassHistory.Length / 2
            && bass > average * BeatJump
            && bass > 1e-6
            && this.number - this.lastBeat >= this.beatGapFrames;
        if (isBeat)
        {
            this.lastBeat = this.number;
            this.beats++;
        }
        this.bassHistory[this.historyAt] = bass;
        this.historyAt = (this.historyAt + 1) % this.bassHistory.Length;
        this.historyCount = Math.Min(this.historyCount + 1, this.bassHistory.Length);
        var bassHeight = average <= 0 || silent ? 0 : (float)Math.Clamp(Math.Sqrt(bass / (average * 2.5)), 0, 1);
        this.bassLevel = isBeat ? 1 : Math.Max(bassHeight, this.bassLevel * BandFall);

        this.levelGain = Follow(this.levelGain, rms, silent);
        var level = silent ? 0 : Math.Clamp(rms / this.levelGain, 0, 1);

        // The newest half window as a line, scaled by its own peak lately, so it fills its height.
        var wave = new float[WavePoints];
        var start = WindowSize - Hop;
        var peak = 0f;
        for (var i = 0; i < WavePoints; i++)
        {
            var value = this.window[start + i * Hop / WavePoints];
            wave[i] = value;
            peak = Math.Max(peak, Math.Abs(value));
        }
        this.waveGain = Follow(this.waveGain, peak, silent);
        for (var i = 0; i < WavePoints; i++)
            wave[i] = silent ? 0 : Math.Clamp(wave[i] / this.waveGain, -1, 1);

        this.number++;
        this.Latest = new SoundFrame([.. this.bands], wave, level, this.bassLevel, this.beats, this.number);
    }

    float Magnitude(int bin) => (float)Math.Sqrt(this.real[bin] * this.real[bin] + this.imaginary[bin] * this.imaginary[bin]);

    /// <summary>A gain that rises to a louder value at once and falls slowly; held through silence (a gap between songs).</summary>
    static float Follow(float gain, float value, bool silent)
        => silent ? gain : Math.Max(Math.Max(value, gain * GainFall), SilentRms);

    static int Bin(double hz, int sampleRate) => (int)Math.Round(hz * WindowSize / sampleRate);

    /// <summary>Each band's first and last FFT bin, log spaced from <see cref="LowestHz"/>, never empty and never overlapping.</summary>
    internal static (int From, int To)[] BandBins(int sampleRate, int count)
    {
        var top = Math.Min(HighestHz, sampleRate / 2.0 * 0.95);
        var bins = new (int, int)[count];
        var from = Math.Max(1, Bin(LowestHz, sampleRate));
        for (var b = 0; b < count; b++)
        {
            var edge = LowestHz * Math.Pow(top / LowestHz, (b + 1.0) / count);
            var to = Math.Max(from, Math.Min(WindowSize / 2 - 1, Bin(edge, sampleRate)));
            bins[b] = (from, to);
            from = Math.Min(WindowSize / 2 - 1, to + 1);
        }
        return bins;
    }

    /// <summary>An in-place radix-2 FFT; the lengths are a power of two.</summary>
    internal static void Fft(float[] re, float[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (var length = 2; length <= n; length <<= 1)
        {
            var angle = -2 * Math.PI / length;
            var wr = (float)Math.Cos(angle);
            var wi = (float)Math.Sin(angle);
            for (var i = 0; i < n; i += length)
            {
                float cr = 1, ci = 0;
                for (var k = 0; k < length / 2; k++)
                {
                    var a = i + k;
                    var b = a + length / 2;
                    var tr = re[b] * cr - im[b] * ci;
                    var ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                    var next = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = next;
                }
            }
        }
    }
}

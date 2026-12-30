using Shiny;

namespace Notcho.Services;

/// <summary>
/// Downloads a release's file for the Windows and Linux updaters, and checks it against the release's SHA256SUMS.txt
/// before anything runs it: neither the Windows installer nor the Linux packages are signed, so the checksum the
/// release workflow wrote is the only check there is. A release without one, or a file it doesn't list or that doesn't
/// match, is refused. The Mac's updater checks the bundle's signature and team instead.
/// </summary>
[Singleton]
public sealed class ReleaseDownload
{
    readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(10) };
    readonly ReleaseDownloadLocalized l;

    public ReleaseDownload(Notcho.Services.ReleaseDownloadLocalized l)
    {
        this.l = l;
        this.http.DefaultRequestHeaders.UserAgent.ParseAdd("Notcho");
    }

    /// <summary>
    /// Downloads <paramref name="assetName"/> of the release into <paramref name="folder"/> and returns its path, once it
    /// has matched its checksum. The checksums come first, so nothing is downloaded that couldn't be checked.
    /// </summary>
    /// <exception cref="InvalidOperationException">No checksum for it, or it didn't match; the message is fit to show.</exception>
    public async Task<string> FetchAsync(AppRelease release, string assetName, string folder, IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (release.Checksums is not { } sums)
            throw new InvalidOperationException(this.l.NoChecksumFormat(assetName));
        var text = await this.http.GetStringAsync(sums, cancellationToken).ConfigureAwait(false);
        var expected = ReleaseChecksums.Find(text, assetName) ?? throw new InvalidOperationException(this.l.NoChecksumFormat(assetName));

        var path = Path.Combine(folder, assetName);
        await this.DownloadAsync(release.Download, path, progress, cancellationToken).ConfigureAwait(false);

        var actual = await ReleaseChecksums.HashAsync(path, cancellationToken).ConfigureAwait(false);
        if (actual != expected)
        {
            File.Delete(path);
            throw new InvalidOperationException(this.l.ChecksumMismatch);
        }
        return path;
    }

    async Task DownloadAsync(Uri url, string path, IProgress<double> progress, CancellationToken cancellationToken)
    {
        using var response = await this.http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = File.Create(path);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            done += read;
            if (total is > 0)
                progress.Report(Math.Min(1, (double)done / total.Value));
        }
        progress.Report(1);
    }

    /// <summary>
    /// Takes away the folders earlier updates downloaded into (Notcho-update-* in the temporary folder) that are more
    /// than a day old: the Windows installer runs from its folder after Notcho has quit, so it can't be deleted then.
    /// </summary>
    public static void TidyOldDownloads()
    {
        try
        {
            var old = new DirectoryInfo(Path.GetTempPath())
                .EnumerateDirectories("Notcho-update-*")
                .Where(d => d.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1));
            foreach (var folder in old)
            {
                try { folder.Delete(true); } catch { }
            }
        }
        catch
        {
            // Only tidying: the temporary folder is the system's to clear in the end.
        }
    }
}

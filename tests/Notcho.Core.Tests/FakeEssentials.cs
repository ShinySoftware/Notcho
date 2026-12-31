using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace Notcho.Core.Tests;

/// <summary>
/// The clipboard as MAUI's interface gives it, kept in memory: services take <see cref="IClipboard"/> from the container,
/// never <c>Clipboard.Default</c>, so a test hands this over.
/// </summary>
sealed class FakeClipboard : IClipboard
{
    public string? Text { get; private set; }

    public bool HasText => this.Text != null;

    public event EventHandler<EventArgs>? ClipboardContentChanged;

    public Task<string?> GetTextAsync() => Task.FromResult(this.Text);

    public Task SetTextAsync(string? text)
    {
        this.Text = text;
        this.ClipboardContentChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}

/// <summary>A launcher that opens nothing and remembers what it was asked to open.</summary>
sealed class FakeUriLauncher : ILauncher
{
    public List<string> Opened { get; } = [];

    public Task<bool> CanOpenAsync(Uri uri) => Task.FromResult(true);

    public Task<bool> OpenAsync(Uri uri)
    {
        this.Opened.Add(uri.ToString());
        return Task.FromResult(true);
    }

    public Task<bool> OpenAsync(OpenFileRequest request)
    {
        this.Opened.Add(request.File?.FullPath ?? "");
        return Task.FromResult(true);
    }

    public Task<bool> TryOpenAsync(Uri uri) => this.OpenAsync(uri);
}

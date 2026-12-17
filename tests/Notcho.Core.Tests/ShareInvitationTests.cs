using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The invitation Share copies and sends: in the language picked (Notcho's own until one is), or every language Notcho
/// speaks with the sender's first, and through the public link the hour it lasts and the tunnel's warning page.
/// </summary>
public sealed class ShareInvitationTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-share-" + Guid.NewGuid().ToString("N"));
    readonly ChipStorage storage;
    readonly ServiceProvider provider;

    public ShareInvitationTests()
    {
        Directory.CreateDirectory(this.folder);
        this.storage = new ChipStorage(Path.Combine(this.folder, "chips.db"), new NoLegacy());
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IChipSettingsHost>(this.storage);
        services.AddSingleton<IFileDialogs, NoDialogs>();
        services.AddSingleton<IClipboardWatcher, NoClipboard>();
        services.AddSingleton<IDispatcher, Inline>();
        services.AddSingleton(TimeProvider.System);
        services.AddNotchoChip(new ShareChip());
        this.provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        this.provider.Dispose();
        this.storage.Dispose();
        Directory.Delete(this.folder, recursive: true);
    }

    static string In(string culture, Func<string> make)
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            return make();
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public void EveryLanguageIsInItTheSendersFirst()
    {
        var share = this.provider.GetRequiredService<ShareService>();
        share.SetInviteLanguage(ShareService.AllLanguages);

        var english = In("en", () => share.Invitation("https://example.link/", isPublic: true));
        var spanish = In("es", () => share.Invitation("https://example.link/", isPublic: true));

        Assert.StartsWith("--- English ---", english);
        Assert.StartsWith("--- Español ---", spanish);
        foreach (var heading in new[] { "--- English ---", "--- Français ---", "--- Español ---" })
        {
            Assert.Contains(heading, english);
            Assert.Contains(heading, spanish);
        }
        // Each section really is in its language, whatever the sender's is.
        Assert.Contains("60 minutes, while I'm sharing", spanish);
        Assert.Contains("durante 60 minutos", english);
        Assert.Contains("pendant 60 minutes", english);
        // And writing it leaves the sender's language as it was.
        var after = In("es", () =>
        {
            share.Invitation("https://example.link/", isPublic: true);
            return CultureInfo.CurrentUICulture.Name;
        });
        Assert.Equal("es", after);
    }

    [Fact]
    public void ItsInNotchosOwnLanguageUntilOneIsPicked()
    {
        var share = this.provider.GetRequiredService<ShareService>();

        var spanish = In("es", () => share.Invitation("https://example.link/", isPublic: true));

        Assert.Equal("es", In("es", () => share.InviteLanguage));
        Assert.Contains("durante 60 minutos", spanish);
        Assert.DoesNotContain("---", spanish);
        Assert.DoesNotContain("60 minutes, while I'm sharing", spanish);
        // A language Notcho doesn't write in gets English.
        Assert.Equal("en", In("de", () => share.InviteLanguage));
    }

    [Fact]
    public void APickedLanguageIsTheOnlyOneWhateverTheSendersIs()
    {
        var share = this.provider.GetRequiredService<ShareService>();
        share.SetInviteLanguage("fr");

        var text = In("en", () => share.Invitation("https://example.link/", isPublic: true));
        var subject = In("en", () => share.InvitationSubject());

        Assert.Contains("pendant 60 minutes", text);
        Assert.DoesNotContain("60 minutes, while I'm sharing", text);
        Assert.DoesNotContain("---", text);
        Assert.Equal(text.Split(Environment.NewLine)[0], subject);
        Assert.Equal("fr", this.provider.GetRequiredService<ShareSettings>().ShareInviteLanguage);
        // Writing it in French leaves the sender's language as it was.
        Assert.Equal("en", In("en", () =>
        {
            share.Invitation("https://example.link/", isPublic: true);
            return CultureInfo.CurrentUICulture.Name;
        }));
    }

    [Fact]
    public void ThePublicLinkSaysItsHourAndTheWarningPage()
    {
        var share = this.provider.GetRequiredService<ShareService>();

        var text = In("en", () => share.Invitation("https://example.link/", isPublic: true));

        Assert.Contains("60 minutes", text);
        Assert.Contains("warning page", text);
        Assert.Contains("https://example.link/", text);
    }

    [Fact]
    public void ThisNetworksAddressSaysNothingOfAnHour()
    {
        var share = this.provider.GetRequiredService<ShareService>();

        var text = In("en", () => share.Invitation("https://192.168.1.20:47901/", isPublic: false));

        Assert.DoesNotContain("60 minutes", text);
        Assert.Contains("same network", text);
    }

    [Fact]
    public async Task SharingFilesNamesThemAndKeepsThemForNextTime()
    {
        var file = Path.Combine(this.folder, "notes.txt");
        File.WriteAllText(file, "notes");
        var share = this.provider.GetRequiredService<ShareService>();

        await share.ShareAsync([file, Path.Combine(this.folder, "gone.txt")]);
        try
        {
            Assert.True(share.SharesFiles);
            Assert.True(share.ShowingCode);
            Assert.Equal(["notes.txt"], share.Files.Select(f => f.Name));
            Assert.Equal([file], this.provider.GetRequiredService<ShareSettings>().ShareFiles);

            var text = In("en", () => share.Invitation("http://192.168.1.20:47900/", isPublic: false));
            Assert.Contains("I'm sharing a file with you: \"notes.txt\".", text);
            Assert.Contains("all of them at once as a zip", text);
            Assert.DoesNotContain("folder", text);
        }
        finally
        {
            await share.StopAsync();
        }
    }

    sealed class NoLegacy : ILegacySettings
    {
        public JsonNode? Read(string key, SettingKind kind) => null;
    }

    sealed class NoDialogs : IFileDialogs
    {
        public Task<string?> SaveAsync(string title, string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> OpenAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> PickAnyAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
    }

    sealed class NoClipboard : IClipboardWatcher
    {
        public event EventHandler<string>? TextCopied { add { } remove { } }
        public event EventHandler<byte[]>? ImageCopied { add { } remove { } }
        public void Start() { }
        public void SetText(string text, bool concealed = false) { }
        public void SetImage(byte[] png) { }
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool Dispatch(Action action)
        {
            action();
            return true;
        }
        public bool DispatchDelayed(TimeSpan delay, Action action) => true;
        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}

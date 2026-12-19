using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.StaticFiles;

namespace Notcho.Share.Server;

/// <summary>
/// The media viewer: Notcho.Share.Viewer, a Blazor WebAssembly app published and zipped into this assembly
/// (Notcho.Share.Viewer.zip), served under <see cref="Prefix"/>. The folder page stays plain script; only opening a
/// picture, a video or a sound loads the viewer, so the list never waits on WebAssembly.
/// </summary>
/// <remarks>
/// Every file of it is behind the same sign-in as the page (<see cref="ShareServer"/> checks before it gets here).
/// The viewer reads the share only through the page's own endpoints (<c>/_/api/list</c>, <c>/_/dl</c>, <c>/_/get</c>),
/// so the access code, the read-only rule, a set's ids and the activity record apply to it as they do to the page;
/// nothing here reaches the shared folder.
/// </remarks>
static class ShareViewer
{
    /// <summary>Where the viewer lives: <c>/_/view/#/f/&lt;path&gt;</c> for a file in the folder, <c>/_/view/#/s/&lt;id&gt;</c> for one in a set.</summary>
    public const string Prefix = "/_/view";

    const string Resource = "Notcho.Share.Viewer.zip";

    /// <summary>
    /// The page's policy, plus what WebAssembly needs to start (<c>wasm-unsafe-eval</c>) and the inline styles Blazor's
    /// components set, and <c>blob:</c> for a picture streamed with its progress shown. Still nothing from anywhere else.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; media-src 'self'; connect-src 'self'; font-src 'self' data:; " +
        "base-uri 'self'; frame-ancestors 'none'; form-action 'self'";

    /// <summary>The viewer was built into this assembly. A build that skipped it (<c>SkipShareViewer</c>) only downloads.</summary>
    public static bool IsAvailable { get; } = typeof(ShareViewer).Assembly.GetManifestResourceInfo(Resource) != null;

    /// <summary>The viewer's own page: the page's strings and language are put in it, as they are in the folder page.</summary>
    public static ShareAsset Page { get; } = ShareWeb.Load("view.html", "text/html; charset=utf-8");

    static readonly Lazy<StaticFileMiddleware?> Files = new(() =>
    {
        if (!IsAvailable)
            return null;
        var options = new StaticFileOptions
        {
            Source = new ZipFileSource(typeof(ShareViewer).Assembly, Resource, null!) { PrecompressedEncodings = ["gzip"] },
            RequestPath = Prefix,
            ServePrecompressedFiles = true,
            // Its files keep their names from one Notcho to the next (no fingerprints), so the browser checks back
            // each time; the ETags make that a 304.
            CacheControl = "no-cache"
        };
        // The page is rendered with the visitor's strings (Page), never served as it's stored.
        options.DefaultDocuments.Clear();
        return new StaticFileMiddleware(options);
    });

    /// <summary>The viewer's page, at <c>/_/view/</c> or <c>/_/view/index.html</c>.</summary>
    public static bool IsPage(string path) => path is Prefix + "/" or Prefix + "/index.html";

    /// <summary>Anything of the viewer's: its page and its files.</summary>
    public static bool Owns(string path) => path == Prefix || path.StartsWith(Prefix + "/", StringComparison.Ordinal);

    /// <summary>One of the viewer's files, or a 404 when it isn't one (or the viewer isn't in this build).</summary>
    public static ValueTask ServeFileAsync(HttpContext ctx, RequestDelegate notFound)
        => Files.Value is { } files ? files.InvokeAsync(ctx, notFound) : notFound(ctx);
}

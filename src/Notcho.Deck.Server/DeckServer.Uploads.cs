using Microsoft.Extensions.Logging;
using Notcho.Deck.Modules;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.Tus;

namespace Notcho.Deck.Server;

// Modules' uploads from phones (IDeckUploads): a tus endpoint per module at /api/p/{id}/u, behind the same token check as
// the rest of the API on every request. Each upload belongs to the phone that made it, is held to the module's limit,
// lives in the module's folder (unfinished ones in its .partial, for an hour after their last byte), and lands under a
// name made here. The module only hears of a file once it's whole.
public sealed partial class DeckServer
{
    /// <summary>How long an unfinished upload is kept after its last byte: a phone that slept resumes within it.</summary>
    internal static readonly TimeSpan UploadExpiry = TimeSpan.FromHours(1);

    /// <summary>Where <see cref="ApiAsync"/> leaves the device for the tus endpoint, which ties each upload to it.</summary>
    const string DeviceItem = "notcho.deck.device";

    /// <summary>An extension longer than this isn't kept on an upload's name.</summary>
    const int MaxExtension = 5;

    /// <summary>The upload endpoints of the server as last built, by module id.</summary>
    Dictionary<string, UploadMount> uploadMounts = [];

    sealed record UploadMount(string ModuleId, IDeckUploads Module, DiskTusStore Store, TusMountBuilder Mount);

    /// <summary>
    /// A tus endpoint for each module that takes uploads, on a server being built. The first module with an id keeps it,
    /// as for the sockets.
    /// </summary>
    void MapUploads(HttpServer http)
    {
        var mounts = new Dictionary<string, UploadMount>(StringComparer.Ordinal);
        var takers = this.options.Pages.DistinctBy(m => m.Id).Select(m => (m.Id, Uploads: m as IDeckUploads)).Where(m => m.Uploads != null);
        foreach (var (id, module) in takers)
        {
            var store = new DiskTusStore(Path.Combine(module!.UploadFolder, ".partial"));
            var mount = http.MapTus(DeckRoutes.Uploads(id), o =>
            {
                o.Store = store;
                o.MaxSize = module.MaxUploadBytes;
                o.Expiration = UploadExpiry;
                o.TimeProvider = this.options.Time;
                // A deck's size is known before it's sent, and pieces sent in parallel would only be more to check.
                o.AllowDeferredLength = false;
                o.AllowConcatenation = false;
                o.AllowTermination = true;
                // Another phone asking for this upload is answered as if it weren't there.
                o.OwnerSelector = ctx => ctx.Items.TryGetValue(DeviceItem, out var device) ? device as string : null;
                o.OnBeforeCreateAsync = ctx => this.OnUploadCreating(ctx, module);
                o.OnUploadCompleteAsync = ctx => this.OnUploadCompleteAsync(ctx, id, module, store);
            });
            mounts[id] = new UploadMount(id, module, store, mount);
        }
        this.uploadMounts = mounts;
    }

    ValueTask OnUploadCreating(TusCreateContext ctx, IDeckUploads module)
    {
        var device = ctx.HttpContext.Items.TryGetValue(DeviceItem, out var d) ? d as string : null;
        if (device == null || !Accepts(module, device))
            ctx.Reject(403, L.UploadsOff);
        return ValueTask.CompletedTask;
    }

    bool Accepts(IDeckUploads module, string deviceId)
    {
        try
        {
            return module.AcceptsUploads(deviceId);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "A module couldn't say whether it takes an upload");
            return false;
        }
    }

    /// <summary>
    /// A module's uploads, for a paired phone: only a module that's shown and takes uploads. The device goes with the
    /// request for the tus endpoint to tie the upload to.
    /// </summary>
    async Task ModuleUploadAsync(HttpContext ctx, string moduleId, DeckDevice device, RequestDelegate next)
    {
        if (!this.uploadMounts.ContainsKey(moduleId) || !this.IsShown(moduleId))
        {
            await SendError(ctx, 404, L.NothingHere);
            return;
        }
        if (this.modules.TryGetValue(moduleId, out var module) && !this.Allowed(module, device.Id))
        {
            await SendError(ctx, 403, L.NotAllowed);
            return;
        }
        ctx.Items[DeviceItem] = device.Id;
        await next(ctx);
    }

    /// <summary>
    /// A whole upload: moved out of .partial into the module's folder under a name made here, its leftovers removed, and
    /// handed to the module, which owns the file from then.
    /// </summary>
    async ValueTask OnUploadCompleteAsync(TusCompleteContext ctx, string moduleId, IDeckUploads module, DiskTusStore store)
    {
        var upload = ctx.Upload;
        var name = upload.Metadata != null && upload.Metadata.TryGetValue("filename", out var sent) ? sent ?? "" : "";
        string? landed = Path.Combine(module.UploadFolder, Guid.NewGuid().ToString("N") + SafeExtension(name));
        try
        {
            File.Move(store.GetFilePath(upload.Id), landed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.logger.LogWarning(ex, "A phone's upload couldn't be moved into place");
            landed = null;
        }

        try
        {
            await store.DeleteAsync(upload.Id, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or TusException)
        {
            this.logger.LogDebug(ex, "An upload's leftovers weren't removed");
        }

        if (landed == null)
            throw new TusException(500, L.DidntWork);
        try
        {
            await module.UploadedAsync(new DeckUpload(upload.Owner ?? "", upload.Id, name, landed, upload.Length ?? 0), CancellationToken.None);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The {Module} module couldn't take a phone's upload", moduleId);
            TryDelete(landed);
        }
    }

    /// <summary>The phone's extension, when it's a plain one (letters and digits, short), lower case; else none.</summary>
    internal static string SafeExtension(string fileName)
    {
        var extension = Path.GetExtension(fileName.Replace('\\', '/').Split('/')[^1]);
        var bare = extension.TrimStart('.');
        return bare.Length is > 0 and <= MaxExtension && bare.All(Char.IsAsciiLetterOrDigit) ? "." + bare.ToLowerInvariant() : "";
    }

    /// <summary>A revoked phone's unfinished uploads, deleted: nothing it started is kept for it to finish.</summary>
    async Task ForgetUploadsAsync(string deviceId)
    {
        foreach (var mount in this.uploadMounts.Values)
        {
            try
            {
                var ids = Directory.Exists(mount.Store.Directory)
                    ? Directory.EnumerateFiles(mount.Store.Directory, "*.info").Select(f => Path.GetFileName(f).Split('.')[0]).ToList()
                    : [];
                foreach (var id in ids)
                {
                    var upload = await mount.Store.GetAsync(id, CancellationToken.None);
                    if (upload?.Owner == deviceId)
                        await mount.Store.DeleteAsync(id, CancellationToken.None);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TusException)
            {
                this.logger.LogWarning(ex, "A revoked phone's uploads couldn't all be deleted");
            }
        }
    }

    /// <summary>Unfinished uploads past their hour, deleted now rather than at the next sweep (for the tests' clock).</summary>
    internal async Task RemoveExpiredUploadsAsync()
    {
        foreach (var mount in this.uploadMounts.Values)
            await mount.Mount.RemoveExpiredUploadsAsync(CancellationToken.None);
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the module's own tidying.
        }
    }
}

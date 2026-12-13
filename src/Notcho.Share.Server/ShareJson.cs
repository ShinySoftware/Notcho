using System.Text.Json.Serialization;

namespace Notcho.Share.Server;

/// <summary>A file or folder in a listing.</summary>
/// <param name="Id">In a set of files, what the page asks for it by (<see cref="ShareFileSet"/>); null in a folder.</param>
public sealed record ShareEntry(string Name, bool IsFolder, long Size, DateTimeOffset Modified, string? Id = null);

/// <summary>A folder's listing, with what the page may do there.</summary>
/// <param name="Path">The folder, relative to the shared one ("" for the top).</param>
/// <param name="Share">The shared folder's own name, for the page's title.</param>
/// <param name="CanWrite">Uploading, making folders and deleting are allowed.</param>
/// <param name="HasCode">An access code is on, so the page offers to sign out.</param>
/// <param name="IsSet">A set of files rather than a folder: no folders to go into, each downloaded by its id, and all of them as one zip.</param>
public sealed record ShareListing(string Path, string Share, bool CanWrite, bool HasCode, IReadOnlyList<ShareEntry> Entries, bool IsSet = false);

public sealed record ShareEnterRequest(string? Code);

public sealed record ShareFolderRequest(string? Path, string? Name);

public sealed record SharePathRequest(string? Path);

public sealed record ShareError(string Error);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ShareListing))]
[JsonSerializable(typeof(ShareEnterRequest))]
[JsonSerializable(typeof(ShareFolderRequest))]
[JsonSerializable(typeof(SharePathRequest))]
[JsonSerializable(typeof(ShareError))]
partial class ShareJson : JsonSerializerContext;

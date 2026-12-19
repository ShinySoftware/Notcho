using System.Text.Json.Serialization;

namespace Notcho.Share.Server;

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

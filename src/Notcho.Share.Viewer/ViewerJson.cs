using System.Text.Json.Serialization;
using Notcho.Share.Server;

namespace Notcho.Share.Viewer;

/// <summary>
/// The viewer's JSON, generated rather than reflected: it's trimmed WebAssembly. The listing as the share writes it
/// (camel case), and the page's strings as the server puts them in the page.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ShareListing))]
[JsonSerializable(typeof(Dictionary<string, string>))]
partial class ViewerJson : JsonSerializerContext;

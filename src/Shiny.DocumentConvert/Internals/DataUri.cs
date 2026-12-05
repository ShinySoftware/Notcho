namespace Shiny.DocumentConvert.Internals;

static class DataUri
{
    public static bool TryParse(string uri, out byte[] data, out string contentType)
    {
        data = [];
        contentType = "";
        if (!uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;

        var comma = uri.IndexOf(',');
        if (comma < 0)
            return false;

        var header = uri[5..comma];
        if (!header.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            return false;

        contentType = header[..^7];
        try
        {
            data = Convert.FromBase64String(uri[(comma + 1)..]);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }


    // the content type comes from the document read: anything but a plain "type/subtype" could break out of the
    // attribute or link it's written into
    public static string Create(byte[] data, string contentType)
        => $"data:{(IsPlainType(contentType) ? contentType : "application/octet-stream")};base64,{Convert.ToBase64String(data)}";


    static bool IsPlainType(string? contentType)
    {
        if (contentType == null)
            return false;
        var slash = contentType.IndexOf('/');
        return slash > 0
            && slash < contentType.Length - 1
            && contentType.IndexOf('/', slash + 1) < 0
            && contentType.All(c => Char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '+' or '-' or '_');
    }
}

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


    public static string Create(byte[] data, string contentType)
        => $"data:{contentType};base64,{Convert.ToBase64String(data)}";
}

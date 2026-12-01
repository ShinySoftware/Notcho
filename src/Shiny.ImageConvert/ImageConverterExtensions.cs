namespace Shiny.ImageConvert;

public static class ImageConverterExtensions
{
    /// <summary>
    /// Converts a file. When <see cref="ImageConvertOptions.Format"/> is null the output file extension picks the format.
    /// </summary>
    public static async Task<ImageInfo> ConvertFileAsync(
        this IImageConverter converter,
        string inputPath,
        string outputPath,
        ImageConvertOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        options ??= ImageConvertOptions.Default;
        if (options.Format == null && ImageFormatExtensions.TryParseFromPath(outputPath, out var format))
            options = options with { Format = format };

        await using var input = File.OpenRead(inputPath);
        using var buffer = new MemoryStream();
        var info = await converter.ConvertAsync(input, buffer, options, cancellationToken).ConfigureAwait(false);

        // only touch the output once the conversion has succeeded
        buffer.Position = 0;
        await using var output = File.Create(outputPath);
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        return info;
    }


    public static async Task<byte[]> ConvertAsync(
        this IImageConverter converter,
        byte[] input,
        ImageConvertOptions options,
        CancellationToken cancellationToken = default
    )
    {
        using var inStream = new MemoryStream(input, false);
        using var outStream = new MemoryStream();
        await converter.ConvertAsync(inStream, outStream, options, cancellationToken).ConfigureAwait(false);
        return outStream.ToArray();
    }


    /// <summary>
    /// Shortcut for a proportional resize that keeps the source format.
    /// </summary>
    public static Task<ImageInfo> ResizeAsync(
        this IImageConverter converter,
        Stream input,
        Stream output,
        int maxWidth,
        int maxHeight,
        int quality = 85,
        CancellationToken cancellationToken = default
    )
        => converter.ConvertAsync(input, output, new ImageConvertOptions
        {
            Width = maxWidth,
            Height = maxHeight,
            ResizeMode = ResizeMode.Max,
            Quality = quality
        }, cancellationToken);


    public static async Task<ImageInfo> GetInfoAsync(this IImageConverter converter, string path, CancellationToken cancellationToken = default)
    {
        await using var input = File.OpenRead(path);
        return await converter.GetInfoAsync(input, cancellationToken).ConfigureAwait(false);
    }
}

using Microsoft.Extensions.Logging;
using Shiny.DocumentConvert;
using Shiny.ImageConvert;
using Shiny.MovieConvert;
using ImageFormat = Shiny.ImageConvert.ImageFormat;

namespace Notcho.Services;

public sealed partial class ConvertItem
{
    /// <summary>Its main metadata; null until it's been read, or where nothing here reads it.</summary>
    public FileMetadata? Metadata { get; internal set; }

    /// <summary>What can be done with its metadata: <see cref="MetadataChoice.Keep"/> at least, once it's been read.</summary>
    public IReadOnlyList<MetadataChoice> MetadataChoices { get; internal set; } = [];

    public MetadataChoice MetadataChoice { get; internal set; } = MetadataChoice.Keep;

    /// <summary>The fields as the editor left them, for <see cref="MetadataChoice.Edit"/>.</summary>
    public FileMetadata? EditedMetadata { get; internal set; }

    /// <summary>Whether it's a PDF: one whose properties change by an update added to the end, the earlier ones kept.</summary>
    internal bool KeepsHistory => this.Source is DocumentType.Pdf;
}

/// <summary>
/// The converter's metadata: what a file has, keeping it, taking the location or all of it out, or editing it, as
/// it's converted or saved again in its own format (<see cref="SameFormat"/>).
/// </summary>
public sealed partial class ConverterService
{
    /// <summary>
    /// The id of the target that keeps a file's format. Only its metadata changes, without re-encoding (except
    /// HEIC), unless a size is chosen too: then it's resized in the same format.
    /// </summary>
    public const string SameFormat = "Same";

    public void Choose(string id, MetadataChoice choice)
    {
        if (this.Find(id) is not { } item || item.State is ConvertState.Converting or ConvertState.Reading)
            return;
        item.MetadataChoice = choice;
        if (item.State is ConvertState.Done or ConvertState.Failed)
            item.State = ConvertState.Ready;
        this.OnChanged();
    }

    /// <summary>The editor's fields, written as the file converts.</summary>
    public void Edit(string id, FileMetadata edited)
    {
        if (this.Find(id) is not { } item || item.State is ConvertState.Converting or ConvertState.Reading)
            return;
        item.EditedMetadata = edited;
        this.Choose(id, MetadataChoice.Edit);
    }

    /// <summary>The choices for a file as things stand: removing it all from a PDF only when it's converted.</summary>
    public IReadOnlyList<MetadataChoice> MetadataChoices(ConvertItem item)
        => item.KeepsHistory && item.Target?.Id == SameFormat
            ? item.MetadataChoices.Where(c => c != MetadataChoice.RemoveAll).ToList()
            : item.MetadataChoices;

    /// <summary>
    /// Reads a file's metadata once it's known what it is, and offers its own format as a target where its
    /// metadata can be written.
    /// </summary>
    async Task ReadMetadataAsync(ConvertItem item)
    {
        if (item.State != ConvertState.Ready)
            return;
        try
        {
            var (metadata, writable) = item.Source switch
            {
                ImageFormat format => (await this.ReadImageMetadataAsync(item.Path), this.images.CanWriteMetadata(format)),
                VideoContainer container => (ConverterMetadata.From(await this.movies.GetMetadataAsync(item.Path)), this.movies.CanWriteMetadata(container)),
                DocumentType type => (ConverterMetadata.From(await this.documents.GetMetadataAsync(item.Path)), this.documents.CanWriteMetadata(type)),
                _ => (null, false)
            };
            if (metadata == null)
                return;

            item.Metadata = metadata;
            item.MetadataChoices = ConverterMetadata.Choices(item.Kind, metadata, canRemoveAll: true);
            if (writable)
                item.Targets = [.. item.Targets, new ConvertTarget(SameFormat, $"{item.Format} (same)", System.IO.Path.GetExtension(item.Path))];
        }
        catch (Exception ex)
        {
            // MKV, AVI and WebM need ffprobe: the file still converts, its metadata carried as the library sees fit.
            this.logger.LogInformation(ex, "No metadata for {File}", item.Path);
        }
    }

    async Task<FileMetadata> ReadImageMetadataAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return ConverterMetadata.From(await this.images.GetMetadataAsync(stream));
    }

    /// <summary>
    /// Converts with the metadata choice; or for <see cref="SameFormat"/>, rewrites the metadata only, or resizes
    /// in the same format when a size is chosen.
    /// </summary>
    Task RunWithMetadataAsync(ConvertItem item, ConvertTarget target, string output)
    {
        if (target.Id != SameFormat)
            return this.RunAsync(item, target, output);
        if (this.ChangesContent(item))
            return this.RunAsync(item, target with { Id = item.Source!.ToString()! }, output);
        return this.RewriteMetadataAsync(item, output);
    }

    /// <summary>Whether converting it changes more than its metadata: the pixels or frames are re-encoded.</summary>
    bool ChangesContent(ConvertItem item) => item.CanResize && item.Size != ConvertSize.Original;

    ImageConvertOptions WithMetadata(ConvertItem item, ImageConvertOptions options)
        => ConverterMetadata.WithMetadata(options, item.MetadataChoice, item.Metadata, item.EditedMetadata);

    MovieConvertOptions WithMetadata(ConvertItem item, MovieConvertOptions options)
        => ConverterMetadata.WithMetadata(options, item.MetadataChoice, item.Metadata, item.EditedMetadata);

    DocumentConvertOptions WithMetadata(ConvertItem item, DocumentConvertOptions options)
        => ConverterMetadata.WithMetadata(options, item.MetadataChoice, item.Metadata, item.EditedMetadata);

    /// <summary>
    /// A copy with only its metadata changed. JPEG, PNG and WebP pictures, MP4 and MOV movies and Office documents
    /// keep every byte of their content; HEIC is encoded again at full quality (ImageIO can't change its EXIF in
    /// place), and MKV, AVI and WebM are copied by ffmpeg without re-encoding.
    /// </summary>
    async Task RewriteMetadataAsync(ConvertItem item, string output)
    {
        var before = item.Metadata ?? new FileMetadata();
        var after = item.EditedMetadata ?? before;
        var choice = item.MetadataChoice;
        if (choice == MetadataChoice.Keep)
        {
            File.Copy(item.Path, output);
            return;
        }

        switch (item.Source)
        {
            case ImageFormat:
                byte[] bytes;
                await using (var input = File.OpenRead(item.Path))
                using (var buffer = new MemoryStream())
                {
                    if (choice == MetadataChoice.RemoveAll)
                        await this.images.StripMetadataAsync(input, buffer);
                    else
                        await this.images.WriteMetadataAsync(input, buffer, choice == MetadataChoice.RemoveLocation ? new ImageMetadata { RemoveLocation = true } : ConverterMetadata.ToImage(before, after));
                    bytes = buffer.ToArray();
                }
                await File.WriteAllBytesAsync(output, bytes);
                break;

            case VideoContainer:
                var movie = choice switch
                {
                    MetadataChoice.RemoveAll => ConverterMetadata.StripMovie(),
                    MetadataChoice.RemoveLocation => new MovieMetadata { RemoveLocation = true },
                    _ => ConverterMetadata.ToMovie(before, after)
                };
                await this.movies.WriteMetadataAsync(item.Path, output, movie);
                break;

            case DocumentType type:
                if (choice == MetadataChoice.RemoveAll && item.KeepsHistory)
                    throw new NotSupportedException("a PDF keeps its earlier properties when they're changed in place; convert it to remove them");
                var document = choice == MetadataChoice.RemoveAll
                    ? ConverterMetadata.StripDocument(await this.documents.GetMetadataAsync(item.Path))
                    : ConverterMetadata.ToDocument(before, after);
                var data = await File.ReadAllBytesAsync(item.Path);
                using (var input = new MemoryStream(data, false))
                using (var buffer = new MemoryStream())
                {
                    await this.documents.WriteMetadataAsync(input, buffer, type, document);
                    await File.WriteAllBytesAsync(output, buffer.ToArray());
                }
                break;
        }
    }
}

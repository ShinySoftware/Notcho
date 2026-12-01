using DocumentFormat.OpenXml.CustomProperties;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.VariantTypes;

namespace Shiny.DocumentConvert.Internals;

/// <summary>
/// Core (docProps/core.xml), extended (app.xml) and custom (custom.xml) properties shared by Word and Excel.
/// </summary>
static class OpenXmlMetadata
{
    const string CustomFormatId = "{D5CDD505-2E9C-101B-9397-08002B2CF9AE}";


    public static DocumentMetadata Read(OpenXmlPackage package)
    {
        var core = package.PackageProperties;
        var (app, custom) = package switch
        {
            WordprocessingDocument w => (w.ExtendedFilePropertiesPart?.Properties, w.CustomFilePropertiesPart?.Properties),
            SpreadsheetDocument s => (s.ExtendedFilePropertiesPart?.Properties, s.CustomFilePropertiesPart?.Properties),
            _ => (null, null)
        };

        var customValues = new Dictionary<string, string>();
        if (custom != null)
        {
            foreach (var prop in custom.Elements<CustomDocumentProperty>())
            {
                if (prop.Name?.Value is { } name)
                    customValues[name] = prop.InnerText;
            }
        }

        return new DocumentMetadata
        {
            Title = Clean(core.Title),
            Author = Clean(core.Creator),
            Subject = Clean(core.Subject),
            Keywords = Clean(core.Keywords),
            Description = Clean(core.Description),
            Category = Clean(core.Category),
            LastModifiedBy = Clean(core.LastModifiedBy),
            Created = Utc(core.Created),
            Modified = Utc(core.Modified),
            Creator = Clean(app?.Application?.Text),
            PageCount = int.TryParse(app?.Pages?.Text, out var pages) ? pages : null,
            WordCount = int.TryParse(app?.Words?.Text, out var words) ? words : null,
            Custom = customValues
        };
    }


    /// <summary>
    /// Writes the full metadata set (not a merge - merge before calling).
    /// </summary>
    public static void Write(OpenXmlPackage package, DocumentMetadata m)
    {
        var core = package.PackageProperties;
        core.Title = m.Title;
        core.Creator = m.Author;
        core.Subject = m.Subject;
        core.Keywords = m.Keywords;
        core.Description = m.Description;
        core.Category = m.Category;
        core.LastModifiedBy = m.LastModifiedBy;
        core.Created = m.Created?.UtcDateTime;
        core.Modified = m.Modified?.UtcDateTime;

        if (m.Creator != null)
        {
            var app = package switch
            {
                WordprocessingDocument w => (w.ExtendedFilePropertiesPart ?? w.AddExtendedFilePropertiesPart()),
                SpreadsheetDocument s => (s.ExtendedFilePropertiesPart ?? s.AddExtendedFilePropertiesPart()),
                _ => null
            };
            if (app != null)
            {
                app.Properties ??= new global::DocumentFormat.OpenXml.ExtendedProperties.Properties();
                app.Properties.Application = new global::DocumentFormat.OpenXml.ExtendedProperties.Application(m.Creator);
                app.Properties.Save();
            }
        }

        var customPart = package switch
        {
            WordprocessingDocument w => w.CustomFilePropertiesPart,
            SpreadsheetDocument s => s.CustomFilePropertiesPart,
            _ => null
        };
        if (m.Custom.Count == 0)
        {
            if (customPart != null)
                package.DeletePart(customPart);
            return;
        }

        customPart ??= package switch
        {
            WordprocessingDocument w => w.AddCustomFilePropertiesPart(),
            SpreadsheetDocument s => s.AddCustomFilePropertiesPart(),
            _ => throw new NotSupportedException()
        };

        var props = new Properties();
        var pid = 2; // property ids start at 2
        foreach (var (key, value) in m.Custom)
        {
            props.AppendChild(new CustomDocumentProperty(new VTLPWSTR(value))
            {
                FormatId = CustomFormatId,
                PropertyId = pid++,
                Name = key
            });
        }
        customPart.Properties = props;
        props.Save();
    }


    public static void Rewrite(byte[] data, Stream output, DocumentMetadata update, bool word)
    {
        using var ms = new MemoryStream();
        ms.Write(data);
        ms.Position = 0;

        using (OpenXmlPackage package = word ? WordprocessingDocument.Open(ms, true) : SpreadsheetDocument.Open(ms, true))
        {
            var merged = Read(package).Merge(update);
            Write(package, merged);
        }
        ms.Position = 0;
        ms.CopyTo(output);
    }


    // System.IO.Packaging hands back local time
    static DateTimeOffset? Utc(DateTime? value) => value is { } v
        ? new DateTimeOffset(v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(), TimeSpan.Zero)
        : null;


    static string? Clean(string? value) => String.IsNullOrWhiteSpace(value) ? null : value;
}

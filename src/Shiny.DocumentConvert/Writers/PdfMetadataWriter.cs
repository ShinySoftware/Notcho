using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Shiny.DocumentConvert.Internals;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.CrossReference;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.Writer;

namespace Shiny.DocumentConvert.Writers;

/// <summary>
/// Updates PDF properties with an incremental update: the original bytes are kept as-is and a new Info dictionary (plus
/// refreshed XMP metadata and catalog when the file has XMP) and a cross-reference section are appended. Nothing in the
/// existing file is rewritten, so content, forms, bookmarks and tagging are untouched.
/// </summary>
sealed class PdfMetadataWriter : IMetadataWriter
{
    static readonly string[] StandardKeys = ["Title", "Author", "Subject", "Keywords", "Creator", "Producer", "CreationDate", "ModDate"];


    public void WriteMetadata(byte[] data, Stream output, DocumentMetadata metadata)
    {
        using var pdf = PdfDocument.Open(data);
        if (pdf.IsEncrypted)
            throw new NotSupportedException("Encrypted PDFs cannot have their metadata changed");

        var structure = pdf.Structure;
        var trailer = structure.Trailer;
        var existing = new Readers.PdfDocumentReader().ReadMetadata(data, DocumentConvertOptions.Default);
        var merged = existing.Merge(metadata);

        var nextObject = trailer.Size;
        var objects = new List<(int Number, int Generation, byte[] Body)>();

        // ---- Info dictionary: merged standard + custom values, other (non-text) entries carried over ----
        var info = new StringBuilder("<<");
        void Entry(string key, string? value)
        {
            if (!String.IsNullOrEmpty(value))
                info.Append('/').Append(Name(key)).Append(' ').Append(PdfText(value));
        }
        Entry("Title", merged.Title);
        Entry("Author", merged.Author);
        Entry("Subject", merged.Subject);
        Entry("Keywords", merged.Keywords);
        Entry("Creator", merged.Creator);
        Entry("Producer", existing.Producer);
        Entry("CreationDate", merged.Created is { } c ? PdfDate(c) : null);
        Entry("ModDate", PdfDate(metadata.Modified ?? DateTimeOffset.Now));
        foreach (var (key, value) in merged.Custom)
            Entry(key, value);

        var existingInfo = pdf.Information.DocumentInformationDictionary?.Data ?? new Dictionary<string, IToken>();
        foreach (var (key, token) in existingInfo)
        {
            if (StandardKeys.Contains(key) || token is StringToken or HexToken)
                continue;
            info.Append('/').Append(Name(key)).Append(' ').Append(Serialize(token));
        }
        info.Append(">>");

        var infoNumber = nextObject++;
        objects.Add((infoNumber, 0, Encoding.Latin1.GetBytes(info.ToString())));

        // ---- XMP: readers prefer it over Info, so keep it in step ----
        if (pdf.TryGetXmpMetadata(out var xmp))
        {
            var xml = UpdateXmp(xmp.GetXDocument(), merged, metadata.Modified ?? DateTimeOffset.Now);
            var xmlBytes = Encoding.UTF8.GetBytes(xml);
            var xmpNumber = nextObject++;
            var stream = new MemoryStream();
            stream.Write(Encoding.Latin1.GetBytes($"<</Type/Metadata/Subtype/XML/Length {xmlBytes.Length}>>\nstream\n"));
            stream.Write(xmlBytes);
            stream.Write("\nendstream"u8);
            objects.Add((xmpNumber, 0, stream.ToArray()));

            // replace the catalog (same object number) pointing at the new XMP stream
            var catalog = structure.Catalog.CatalogDictionary.Data
                .ToDictionary(x => NameToken.Create(x.Key), x => x.Value);
            catalog[NameToken.Create("Metadata")] = new IndirectReferenceToken(new IndirectReference(xmpNumber, 0));
            objects.Add(((int)trailer.Root.ObjectNumber, trailer.Root.Generation, Encoding.Latin1.GetBytes(Serialize(new DictionaryToken(catalog)))));
        }

        // ---- append objects + cross reference ----
        output.Write(data);
        var position = (long)data.Length;
        void Write(byte[] bytes)
        {
            output.Write(bytes);
            position += bytes.Length;
        }
        void WriteText(string text) => Write(Encoding.Latin1.GetBytes(text));

        if (data.Length > 0 && data[^1] != '\n' && data[^1] != '\r')
            WriteText("\n");

        var offsets = new List<(int Number, int Generation, long Offset)>();
        foreach (var (number, generation, body) in objects)
        {
            offsets.Add((number, generation, position));
            WriteText($"{number} {generation} obj\n");
            Write(body);
            WriteText("\nendobj\n");
        }

        var root = $"{trailer.Root.ObjectNumber} {trailer.Root.Generation} R";
        var id = trailer.Identifier is { Count: > 0 } ids ? "/ID[" + String.Join("", ids.Select(Serialize)) + "]" : "";
        var prev = structure.XrefOffset;

        // match the style of the newest cross reference section
        var latest = structure.CrossReferenceTable.Parts.FirstOrDefault(x => x.Offset == prev) ?? structure.CrossReferenceTable.Parts.MaxBy(x => x.Offset);
        if (latest?.Type == CrossReferenceType.Stream)
        {
            // files using xref streams get an xref stream update
            var xrefNumber = nextObject++;
            offsets.Add((xrefNumber, 0, position));
            offsets.Sort((a, b) => a.Number.CompareTo(b.Number));

            var entries = new MemoryStream();
            foreach (var (_, generation, offset) in offsets)
            {
                entries.WriteByte(1);
                entries.Write([(byte)(offset >> 24), (byte)(offset >> 16), (byte)(offset >> 8), (byte)offset]);
                entries.Write([(byte)(generation >> 8), (byte)generation]);
            }
            var index = String.Join(" ", offsets.Select(x => $"{x.Number} 1"));
            WriteText($"{xrefNumber} 0 obj\n<</Type/XRef/Size {nextObject}/Index[{index}]/W[1 4 2]/Root {root}/Info {infoNumber} 0 R/Prev {prev}{id}/Length {entries.Length}>>\nstream\n");
            Write(entries.ToArray());
            WriteText("\nendstream\nendobj\n");
            WriteText($"startxref\n{offsets.Single(x => x.Number == xrefNumber).Offset}\n%%EOF\n");
        }
        else
        {
            var xrefStart = position;
            var sb = new StringBuilder("xref\n");
            foreach (var (number, generation, offset) in offsets.OrderBy(x => x.Number))
                sb.Append(CultureInfo.InvariantCulture, $"{number} 1\n{offset:D10} {generation:D5} n\r\n");

            sb.Append(CultureInfo.InvariantCulture, $"trailer\n<</Size {nextObject}/Root {root}/Info {infoNumber} 0 R/Prev {prev}{id}>>\nstartxref\n{xrefStart}\n%%EOF\n");
            WriteText(sb.ToString());
        }
    }


    static string UpdateXmp(XDocument doc, DocumentMetadata m, DateTimeOffset modified)
    {
        XNamespace rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        XNamespace xmpNs = "http://ns.adobe.com/xap/1.0/";
        XNamespace pdfNs = "http://ns.adobe.com/pdf/1.3/";
        XNamespace xml = XNamespace.Xml;

        var rdfRoot = doc.Descendants(rdf + "RDF").FirstOrDefault();
        if (rdfRoot == null)
            return doc.ToString(SaveOptions.DisableFormatting);

        var descriptions = rdfRoot.Elements(rdf + "Description").ToList();
        if (descriptions.Count == 0)
        {
            var created = new XElement(rdf + "Description", new XAttribute(rdf + "about", ""));
            rdfRoot.Add(created);
            descriptions.Add(created);
        }

        void Set(XNamespace ns, string local, Func<XElement>? build)
        {
            foreach (var d in descriptions)
            {
                d.Attribute(ns + local)?.Remove();
                d.Elements(ns + local).Remove();
            }
            if (build == null)
                return;

            // put it where that namespace already lives, else the first description
            var target = descriptions.FirstOrDefault(d => d.Attributes().Any(a => a.IsNamespaceDeclaration && a.Value == ns.NamespaceName)) ?? descriptions[0];
            target.Add(build());
        }

        Func<XElement>? Alt(XNamespace ns, string local, string? value) => String.IsNullOrEmpty(value) ? null
            : () => new XElement(ns + local, new XElement(rdf + "Alt", new XElement(rdf + "li", new XAttribute(xml + "lang", "x-default"), value)));

        Func<XElement>? Simple(XNamespace ns, string local, string? value) => String.IsNullOrEmpty(value) ? null
            : () => new XElement(ns + local, value);

        Set(dc, "title", Alt(dc, "title", m.Title));
        Set(dc, "description", Alt(dc, "description", m.Description ?? m.Subject));
        Set(dc, "creator", String.IsNullOrEmpty(m.Author) ? null
            : () => new XElement(dc + "creator", new XElement(rdf + "Seq", m.Author.Split(';').Select(a => new XElement(rdf + "li", a.Trim())))));
        Set(dc, "subject", String.IsNullOrEmpty(m.Keywords) ? null
            : () => new XElement(dc + "subject", new XElement(rdf + "Bag", m.Keywords.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(k => new XElement(rdf + "li", k)))));
        Set(pdfNs, "Keywords", Simple(pdfNs, "Keywords", m.Keywords));
        Set(xmpNs, "CreatorTool", Simple(xmpNs, "CreatorTool", m.Creator));
        Set(xmpNs, "CreateDate", Simple(xmpNs, "CreateDate", m.Created?.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture)));
        Set(xmpNs, "ModifyDate", Simple(xmpNs, "ModifyDate", modified.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture)));
        Set(xmpNs, "MetadataDate", Simple(xmpNs, "MetadataDate", modified.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture)));

        // keep the xpacket wrapper processing instructions
        var body = doc.Root!.ToString(SaveOptions.DisableFormatting);
        return "<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>" + body + "<?xpacket end=\"w\"?>";
    }


    static string Serialize(IToken token)
    {
        using var ms = new MemoryStream();
        TokenWriter.Instance.WriteToken(token, ms);
        return Encoding.Latin1.GetString(ms.ToArray());
    }


    // "D:20260102030405+05'00'"
    static string PdfDate(DateTimeOffset date)
    {
        var offset = date.Offset;
        var sign = offset < TimeSpan.Zero ? '-' : '+';
        return date.ToString("'D:'yyyyMMddHHmmss", CultureInfo.InvariantCulture)
            + (offset == TimeSpan.Zero ? "Z" : $"{sign}{Math.Abs(offset.Hours):D2}'{Math.Abs(offset.Minutes):D2}'");
    }


    /// <summary>
    /// ASCII as an escaped literal string, anything else as UTF-16BE hex with a BOM.
    /// </summary>
    static string PdfText(string value)
    {
        if (value.All(c => c >= 32 && c < 127))
            return "(" + value.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)") + ")";

        var bytes = Encoding.BigEndianUnicode.GetBytes(value);
        return "<FEFF" + Convert.ToHexString(bytes) + ">";
    }


    static string Name(string key)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(key))
        {
            if (b < 33 || b > 126 || "/()<>[]{}%#".Contains((char)b))
                sb.Append('#').Append(b.ToString("X2"));
            else
                sb.Append((char)b);
        }
        return sb.ToString();
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Jellyfin.Plugin.Kindle.Normalization;

namespace Jellyfin.Plugin.Kindle.Local;

/// <summary>
/// Reads OPF metadata and embedded cover images from <c>.epub</c> archives and Calibre sidecar <c>metadata.opf</c> files.
/// </summary>
public sealed partial class EpubMetadataReader
{
    private static readonly XNamespace DcNs = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace ContainerNs = "urn:oasis:names:tc:opendocument:xmlns:container";

    [GeneratedRegex(@"<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();

    /// <summary>
    /// Extracts metadata from a <c>.epub</c> file or sidecar <c>metadata.opf</c> next to the book file.
    /// </summary>
    /// <param name="bookPath">Absolute path to the book file.</param>
    /// <returns>Parsed <see cref="EpubMetadata"/>, or <c>null</c> if unavailable.</returns>
    public EpubMetadata? ReadFromBookPath(string? bookPath)
    {
        if (string.IsNullOrWhiteSpace(bookPath) || !File.Exists(bookPath))
        {
            return null;
        }

        EpubMetadata? epubMeta = null;
        if (bookPath.EndsWith(".epub", StringComparison.OrdinalIgnoreCase))
        {
            epubMeta = ReadFromEpubFile(bookPath);
        }

        // Check Calibre-style sidecar metadata.opf in the same directory
        var dir = Path.GetDirectoryName(bookPath);
        if (!string.IsNullOrEmpty(dir))
        {
            var sidecarPath = Path.Combine(dir, "metadata.opf");
            if (File.Exists(sidecarPath))
            {
                var sidecar = ReadFromOpfFile(sidecarPath);
                if (sidecar is not null)
                {
                    return Merge(sidecar, epubMeta);
                }
            }
        }

        return epubMeta;
    }

    /// <summary>
    /// Reads metadata from an EPUB archive file.
    /// </summary>
    /// <param name="epubPath">Absolute path to the <c>.epub</c> file.</param>
    /// <returns>Parsed <see cref="EpubMetadata"/>, or <c>null</c>.</returns>
    public EpubMetadata? ReadFromEpubFile(string epubPath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(epubPath);
            var opfEntry = FindOpfEntry(archive);
            if (opfEntry is null)
            {
                return null;
            }

            using var stream = opfEntry.Open();
            var doc = XDocument.Load(stream);
            var opfDir = GetArchiveDirectory(opfEntry.FullName);
            return ParseOpfDocument(doc, opfDir, epubPath);
        }
        catch (InvalidDataException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads metadata from a standalone OPF XML file.
    /// </summary>
    /// <param name="opfPath">Absolute path to the <c>.opf</c> file.</param>
    /// <returns>Parsed <see cref="EpubMetadata"/>, or <c>null</c>.</returns>
    public EpubMetadata? ReadFromOpfFile(string opfPath)
    {
        try
        {
            var doc = XDocument.Load(opfPath);
            return ParseOpfDocument(doc, string.Empty, opfPath);
        }
        catch (IOException)
        {
            return null;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// Extracts the embedded cover image bytes and file extension from an EPUB archive.
    /// </summary>
    /// <param name="epubPath">Absolute path to the <c>.epub</c> file.</param>
    /// <returns>Tuple of image bytes and suggested file extension (e.g. <c>.jpg</c>), or <c>null</c>.</returns>
    public (byte[] Data, string Extension)? ExtractCoverImage(string? epubPath)
    {
        if (string.IsNullOrWhiteSpace(epubPath)
            || !epubPath.EndsWith(".epub", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(epubPath))
        {
            return null;
        }

        try
        {
            using var archive = ZipFile.OpenRead(epubPath);
            var opfEntry = FindOpfEntry(archive);
            if (opfEntry is null)
            {
                return null;
            }

            XDocument doc;
            using (var opfStream = opfEntry.Open())
            {
                doc = XDocument.Load(opfStream);
            }

            var opfDir = GetArchiveDirectory(opfEntry.FullName);
            var meta = ParseOpfDocument(doc, opfDir, epubPath);
            if (string.IsNullOrEmpty(meta?.CoverEntryPath))
            {
                return null;
            }

            var coverEntry = FindEntryIgnoreCase(archive, meta.CoverEntryPath);
            if (coverEntry is null || coverEntry.Length <= 0 || coverEntry.Length > 25 * 1024 * 1024)
            {
                return null;
            }

            using var imgStream = coverEntry.Open();
            using var ms = new MemoryStream();
            imgStream.CopyTo(ms);
            var ext = ResolveImageExtension(meta.CoverEntryPath, meta.CoverMediaType);
            return (ms.ToArray(), ext);
        }
        catch (InvalidDataException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Parses an OPF <see cref="XDocument"/> into an <see cref="EpubMetadata"/> record.
    /// </summary>
    /// <param name="doc">Loaded OPF XML document.</param>
    /// <param name="opfDirectory">Relative directory of the OPF entry inside the EPUB.</param>
    /// <param name="sourcePath">Optional source file path for fallback ASIN extraction.</param>
    /// <returns>Parsed <see cref="EpubMetadata"/>.</returns>
    public static EpubMetadata ParseOpfDocument(XDocument doc, string opfDirectory, string? sourcePath = null)
    {
        var metadataEl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "metadata");
        var manifestEl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "manifest");

        string? title = null;
        var authors = new List<string>();
        string? publisher = null;
        string? description = null;
        DateTime? publishedDate = null;
        string? language = null;
        var subjects = new List<string>();
        var identifiers = new List<string>();
        string? seriesName = null;
        int? volumeIndex = null;
        string? coverId = null;

        if (metadataEl is not null)
        {
            title = FirstText(metadataEl, DcNs + "title") ?? FirstLocalText(metadataEl, "title");
            publisher = FirstText(metadataEl, DcNs + "publisher") ?? FirstLocalText(metadataEl, "publisher");
            language = FirstText(metadataEl, DcNs + "language") ?? FirstLocalText(metadataEl, "language");

            var rawDesc = FirstText(metadataEl, DcNs + "description") ?? FirstLocalText(metadataEl, "description");
            if (!string.IsNullOrWhiteSpace(rawDesc))
            {
                description = CleanHtml(rawDesc);
            }

            var rawDate = FirstText(metadataEl, DcNs + "date") ?? FirstLocalText(metadataEl, "date");
            publishedDate = TryParseOpfDate(rawDate);

            foreach (var creator in metadataEl.Elements().Where(e => e.Name.LocalName == "creator"))
            {
                var val = creator.Value.Trim();
                if (val.Length > 0)
                {
                    authors.Add(val);
                }
            }

            foreach (var subject in metadataEl.Elements().Where(e => e.Name.LocalName == "subject"))
            {
                var val = subject.Value.Trim();
                if (val.Length > 0)
                {
                    subjects.Add(val);
                }
            }

            foreach (var idEl in metadataEl.Elements().Where(e => e.Name.LocalName == "identifier"))
            {
                var val = idEl.Value.Trim();
                if (val.Length > 0)
                {
                    identifiers.Add(val);
                }
            }

            foreach (var meta in metadataEl.Elements().Where(e => e.Name.LocalName == "meta"))
            {
                var nameAttr = meta.Attribute("name")?.Value;
                var contentAttr = meta.Attribute("content")?.Value;
                var propAttr = meta.Attribute("property")?.Value;

                if (string.Equals(nameAttr, "cover", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(contentAttr))
                {
                    coverId = contentAttr.Trim();
                }
                else if (string.Equals(nameAttr, "calibre:series", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(contentAttr))
                {
                    seriesName = contentAttr.Trim();
                }
                else if (string.Equals(nameAttr, "calibre:series_index", StringComparison.OrdinalIgnoreCase)
                         && double.TryParse(contentAttr, NumberStyles.Float, CultureInfo.InvariantCulture, out var idx)
                         && idx >= 1)
                {
                    volumeIndex = (int)Math.Round(idx, MidpointRounding.AwayFromZero);
                }
                else if (string.Equals(propAttr, "belongs-to-collection", StringComparison.OrdinalIgnoreCase)
                         && !string.IsNullOrWhiteSpace(meta.Value))
                {
                    seriesName ??= meta.Value.Trim();
                }
                else if (string.Equals(propAttr, "group-position", StringComparison.OrdinalIgnoreCase)
                         && double.TryParse(meta.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pos)
                         && pos >= 1)
                {
                    volumeIndex ??= (int)Math.Round(pos, MidpointRounding.AwayFromZero);
                }
            }
        }

        string? coverPath = null;
        string? coverMediaType = null;
        if (manifestEl is not null)
        {
            var items = manifestEl.Elements().Where(e => e.Name.LocalName == "item").ToList();
            XElement? coverItem = null;

            // 1. EPUB3 properties="cover-image"
            coverItem = items.FirstOrDefault(i =>
                (i.Attribute("properties")?.Value ?? string.Empty)
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Contains("cover-image", StringComparer.OrdinalIgnoreCase));

            // 2. EPUB2 <meta name="cover" content="cover-id" />
            if (coverItem is null && !string.IsNullOrEmpty(coverId))
            {
                coverItem = items.FirstOrDefault(i =>
                    string.Equals(i.Attribute("id")?.Value, coverId, StringComparison.OrdinalIgnoreCase));
            }

            // 3. Heuristic: manifest image item whose id or href contains "cover"
            if (coverItem is null)
            {
                coverItem = items.FirstOrDefault(i =>
                {
                    var mt = i.Attribute("media-type")?.Value ?? string.Empty;
                    if (!mt.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }

                    var id = i.Attribute("id")?.Value ?? string.Empty;
                    var href = i.Attribute("href")?.Value ?? string.Empty;
                    return id.Contains("cover", StringComparison.OrdinalIgnoreCase)
                        || href.Contains("cover", StringComparison.OrdinalIgnoreCase);
                });
            }

            // 4. Fallback: first image item in manifest (common for fixed-layout manga EPUBs)
            coverItem ??= items.FirstOrDefault(i =>
                (i.Attribute("media-type")?.Value ?? string.Empty)
                    .StartsWith("image/", StringComparison.OrdinalIgnoreCase));

            if (coverItem is not null)
            {
                var href = coverItem.Attribute("href")?.Value;
                if (!string.IsNullOrWhiteSpace(href))
                {
                    var decodedHref = Uri.UnescapeDataString(href.Trim());
                    coverPath = CombineArchivePath(opfDirectory, decodedHref);
                    coverMediaType = coverItem.Attribute("media-type")?.Value;
                }
            }
        }

        if (!string.IsNullOrEmpty(sourcePath))
        {
            identifiers.Add(sourcePath);
        }

        var asin = AsinExtractor.FirstAsin(identifiers);
        var isbn = AsinExtractor.FirstIsbn(identifiers);

        return new EpubMetadata
        {
            Title = title,
            Authors = authors,
            Publisher = publisher,
            Description = description,
            PublishedDate = publishedDate,
            Language = language,
            Subjects = subjects,
            Asin = asin,
            Isbn = isbn,
            SeriesName = seriesName,
            VolumeIndex = volumeIndex,
            CoverEntryPath = coverPath,
            CoverMediaType = coverMediaType,
        };
    }

    private static ZipArchiveEntry? FindOpfEntry(ZipArchive archive)
    {
        var containerEntry = FindEntryIgnoreCase(archive, "META-INF/container.xml");
        if (containerEntry is not null)
        {
            try
            {
                using var stream = containerEntry.Open();
                var doc = XDocument.Load(stream);
                var rootfile = doc.Descendants(ContainerNs + "rootfile").FirstOrDefault()
                    ?? doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile");
                var fullPath = rootfile?.Attribute("full-path")?.Value;
                if (!string.IsNullOrWhiteSpace(fullPath))
                {
                    var entry = FindEntryIgnoreCase(archive, fullPath.Trim());
                    if (entry is not null)
                    {
                        return entry;
                    }
                }
            }
            catch (System.Xml.XmlException)
            {
                // Fall back to scanning for *.opf below.
            }
        }

        return archive.Entries.FirstOrDefault(e =>
            e.FullName.EndsWith(".opf", StringComparison.OrdinalIgnoreCase));
    }

    private static ZipArchiveEntry? FindEntryIgnoreCase(ZipArchive archive, string path)
    {
        var normalized = path.Replace('\\', '/').TrimStart('/');
        return archive.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName.Replace('\\', '/').TrimStart('/'), normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string GetArchiveDirectory(string entryPath)
    {
        var normalized = entryPath.Replace('\\', '/');
        var idx = normalized.LastIndexOf('/');
        return idx > 0 ? normalized[..idx] : string.Empty;
    }

    private static string CombineArchivePath(string dir, string relative)
    {
        var rel = relative.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(dir))
        {
            return rel;
        }

        var segments = new Stack<string>();
        foreach (var seg in string.Concat(dir, "/", rel).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".")
            {
                continue;
            }

            if (seg == ".." && segments.Count > 0)
            {
                segments.Pop();
            }
            else if (seg != "..")
            {
                segments.Push(seg);
            }
        }

        return string.Join('/', segments.Reverse());
    }

    private static string? FirstText(XElement parent, XName name)
    {
        var val = parent.Element(name)?.Value.Trim();
        return string.IsNullOrEmpty(val) ? null : val;
    }

    private static string? FirstLocalText(XElement parent, string localName)
    {
        var val = parent.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value.Trim();
        return string.IsNullOrEmpty(val) ? null : val;
    }

    private static string CleanHtml(string html)
    {
        var text = HtmlTagRegex().Replace(html, " ");
        text = System.Net.WebUtility.HtmlDecode(text);
        return BookTextNormalizer.CollapseSpaces(text);
    }

    private static DateTime? TryParseOpfDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
        {
            return dt;
        }

        if (trimmed.Length >= 4 && int.TryParse(trimmed[..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var year) && year >= 1900 && year <= 2100)
        {
            return new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        }

        return null;
    }

    private static string ResolveImageExtension(string path, string? mediaType)
    {
        if (string.Equals(mediaType, "image/png", StringComparison.OrdinalIgnoreCase))
        {
            return ".png";
        }

        if (string.Equals(mediaType, "image/webp", StringComparison.OrdinalIgnoreCase))
        {
            return ".webp";
        }

        var ext = Path.GetExtension(path);
        return string.IsNullOrEmpty(ext) ? ".jpg" : ext.ToLowerInvariant();
    }

    private static EpubMetadata Merge(EpubMetadata primary, EpubMetadata? fallback)
    {
        if (fallback is null)
        {
            return primary;
        }

        return new EpubMetadata
        {
            Title = primary.Title ?? fallback.Title,
            Authors = primary.Authors.Count > 0 ? primary.Authors : fallback.Authors,
            Publisher = primary.Publisher ?? fallback.Publisher,
            Description = primary.Description ?? fallback.Description,
            PublishedDate = primary.PublishedDate ?? fallback.PublishedDate,
            Language = primary.Language ?? fallback.Language,
            Subjects = primary.Subjects.Count > 0 ? primary.Subjects : fallback.Subjects,
            Asin = primary.Asin ?? fallback.Asin,
            Isbn = primary.Isbn ?? fallback.Isbn,
            SeriesName = primary.SeriesName ?? fallback.SeriesName,
            VolumeIndex = primary.VolumeIndex ?? fallback.VolumeIndex,
            CoverEntryPath = fallback.CoverEntryPath ?? primary.CoverEntryPath,
            CoverMediaType = fallback.CoverMediaType ?? primary.CoverMediaType,
        };
    }
}

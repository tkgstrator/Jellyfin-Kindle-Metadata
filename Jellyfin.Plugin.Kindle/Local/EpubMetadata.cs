using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Kindle.Local;

/// <summary>
/// Metadata extracted locally from an embedded EPUB OPF document or sidecar <c>metadata.opf</c>.
/// </summary>
public sealed record EpubMetadata
{
    /// <summary>
    /// Gets the raw book title from <c>dc:title</c>.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Gets the authors from <c>dc:creator</c> elements.
    /// </summary>
    public IReadOnlyList<string> Authors { get; init; } = [];

    /// <summary>
    /// Gets the publisher from <c>dc:publisher</c>.
    /// </summary>
    public string? Publisher { get; init; }

    /// <summary>
    /// Gets the overview/description from <c>dc:description</c>.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// Gets the publication date parsed from <c>dc:date</c>.
    /// </summary>
    public DateTime? PublishedDate { get; init; }

    /// <summary>
    /// Gets the language code from <c>dc:language</c>.
    /// </summary>
    public string? Language { get; init; }

    /// <summary>
    /// Gets the subjects/genres from <c>dc:subject</c> elements.
    /// </summary>
    public IReadOnlyList<string> Subjects { get; init; } = [];

    /// <summary>
    /// Gets the Kindle ASIN extracted from <c>dc:identifier</c> or path.
    /// </summary>
    public string? Asin { get; init; }

    /// <summary>
    /// Gets the ISBN-13/ISBN-10 extracted from <c>dc:identifier</c>.
    /// </summary>
    public string? Isbn { get; init; }

    /// <summary>
    /// Gets the explicit series name from <c>calibre:series</c> or EPUB3 <c>belongs-to-collection</c>.
    /// </summary>
    public string? SeriesName { get; init; }

    /// <summary>
    /// Gets the explicit volume index from <c>calibre:series_index</c> or EPUB3 <c>group-position</c>.
    /// </summary>
    public int? VolumeIndex { get; init; }

    /// <summary>
    /// Gets the archive entry path to the cover image inside the EPUB, if resolved.
    /// </summary>
    public string? CoverEntryPath { get; init; }

    /// <summary>
    /// Gets the MIME media type of the cover image, if known.
    /// </summary>
    public string? CoverMediaType { get; init; }
}

using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Kindle.Catalog;

/// <summary>
/// Unified metadata result returned by remote book catalog sources (OpenBD, Google Books, NDL, Rakuten Books).
/// </summary>
public sealed record BookCatalogEntry
{
    /// <summary>
    /// Gets the source name (e.g. <c>OpenBD</c>, <c>GoogleBooks</c>, <c>NDL</c>, <c>RakutenBooks</c>).
    /// </summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>
    /// Gets the book title.
    /// </summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// Gets the optional sort title / reading key (e.g. OpenBD <c>collationkey</c>).
    /// </summary>
    public string? SortTitle { get; init; }

    /// <summary>
    /// Gets the list of authors.
    /// </summary>
    public IReadOnlyList<string> Authors { get; init; } = [];

    /// <summary>
    /// Gets the publisher name.
    /// </summary>
    public string? Publisher { get; init; }

    /// <summary>
    /// Gets the book overview/synopsis.
    /// </summary>
    public string? Overview { get; init; }

    /// <summary>
    /// Gets the publication date.
    /// </summary>
    public DateTime? PublishedDate { get; init; }

    /// <summary>
    /// Gets the series name if explicitly provided by the catalog.
    /// </summary>
    public string? SeriesName { get; init; }

    /// <summary>
    /// Gets the volume number if explicitly provided.
    /// </summary>
    public int? VolumeIndex { get; init; }

    /// <summary>
    /// Gets the genres or categories.
    /// </summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>
    /// Gets the Kindle ASIN if known.
    /// </summary>
    public string? Asin { get; init; }

    /// <summary>
    /// Gets the ISBN-13/ISBN-10 if known.
    /// </summary>
    public string? Isbn { get; init; }

    /// <summary>
    /// Gets the cover image URL if available.
    /// </summary>
    public string? CoverUrl { get; init; }
}

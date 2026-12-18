using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.Kindle.Catalog;

/// <summary>
/// Abstraction over remote Japanese and English book metadata sources.
/// </summary>
public interface IBookCatalog
{
    /// <summary>
    /// Looks up a book by ISBN (OpenBD, Rakuten, Google Books) or title/author fallback.
    /// </summary>
    /// <param name="isbn">Optional ISBN-10/ISBN-13.</param>
    /// <param name="asin">Optional Kindle ASIN.</param>
    /// <param name="title">Optional title query.</param>
    /// <param name="author">Optional author hint.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matching catalog entries ordered by relevance.</returns>
    Task<IReadOnlyList<BookCatalogEntry>> SearchAsync(
        string? isbn,
        string? asin,
        string? title,
        string? author,
        CancellationToken cancellationToken);

    /// <summary>
    /// Probes Amazon's ASIN Image CDN to verify whether a high-resolution JPEG cover exists for the given ASIN.
    /// </summary>
    /// <param name="asin">10-character Kindle ASIN.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Verified cover URL, or <c>null</c> if the CDN returns a 1x1 GIF placeholder or error.</returns>
    Task<string?> ResolveAmazonAsinCoverUrlAsync(string asin, CancellationToken cancellationToken);
}

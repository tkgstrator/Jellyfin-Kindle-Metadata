using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Jellyfin.Plugin.Kindle.Configuration;
using Jellyfin.Plugin.Kindle.Normalization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Kindle.Catalog;

/// <summary>
/// Multi-source remote book catalog supporting OpenBD, Rakuten Books, Google Books, NDL OpenSearch,
/// and Amazon ASIN Image CDN with request pacing, 429 cooldowns, and in-memory caching.
/// </summary>
public sealed class BookCatalog : IBookCatalog, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly Func<PluginConfiguration> _configProvider;
    private readonly ILogger<BookCatalog> _logger;
    private readonly SemaphoreSlim _throttleLock = new(1, 1);
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _cooldownUntil = new(StringComparer.Ordinal);
    private DateTimeOffset _lastRequestAt = DateTimeOffset.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="BookCatalog"/> class.
    /// </summary>
    /// <param name="httpClient">HTTP client used for catalog calls.</param>
    /// <param name="configProvider">Accessor for the active plugin configuration.</param>
    /// <param name="logger">Logger instance.</param>
    public BookCatalog(
        HttpClient httpClient,
        Func<PluginConfiguration> configProvider,
        ILogger<BookCatalog> logger)
    {
        _httpClient = httpClient;
        _configProvider = configProvider;
        _logger = logger;
    }

    /// <summary>
    /// Builds the direct Amazon ASIN cover image URL for the given storefront.
    /// </summary>
    /// <param name="asin">Kindle ASIN.</param>
    /// <param name="storefront">Target storefront.</param>
    /// <returns>Candidate Amazon Image CDN URL.</returns>
    public static string BuildAmazonAsinCoverUrl(string asin, KindleStorefront storefront)
    {
        var regionCode = storefront == KindleStorefront.Japan ? "09" : "01";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"https://images-na.ssl-images-amazon.com/images/P/{asin.ToUpperInvariant()}.{regionCode}.LZZZZZZZ.jpg");
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<BookCatalogEntry>> SearchAsync(
        string? isbn,
        string? asin,
        string? title,
        string? author,
        CancellationToken cancellationToken)
    {
        var config = _configProvider();
        var cacheKey = string.Create(
            CultureInfo.InvariantCulture,
            $"search:{isbn ?? string.Empty}|{asin ?? string.Empty}|{title ?? string.Empty}|{author ?? string.Empty}");

        if (config.EnableCache && TryGetCached(cacheKey, out var cached))
        {
            return cached;
        }

        var results = new List<BookCatalogEntry>();

        // 1. OpenBD (zero auth, Japanese ONIX + summary + collationkey) when ISBN is known
        if (config.EnableOpenBd && !string.IsNullOrWhiteSpace(isbn))
        {
            var openBd = await FetchOpenBdAsync(isbn, cancellationToken);
            if (openBd is not null)
            {
                results.Add(openBd);
            }
        }

        // 2. Rakuten Books API (if ApplicationId is configured)
        if (!string.IsNullOrWhiteSpace(config.RakutenApplicationId))
        {
            var rakuten = await FetchRakutenBooksAsync(config.RakutenApplicationId, isbn, title, author, cancellationToken);
            results.AddRange(rakuten);
        }

        // 3. Google Books API (ISBN or title+author)
        if (config.EnableGoogleBooks && results.Count == 0)
        {
            var google = await FetchGoogleBooksAsync(config, isbn, title, author, cancellationToken);
            results.AddRange(google);
        }

        // 4. National Diet Library (NDL) OpenSearch fallback for Japanese books
        if (config.EnableNdlSearch && results.Count == 0 && (!string.IsNullOrWhiteSpace(isbn) || !string.IsNullOrWhiteSpace(title)))
        {
            var ndl = await FetchNdlAsync(isbn, title, author, cancellationToken);
            results.AddRange(ndl);
        }

        // Enrich ASIN cover URL when we have an ASIN and no cover URL yet
        if (config.EnableAmazonAsinCoverCdn && !string.IsNullOrWhiteSpace(asin))
        {
            var asinCover = await ResolveAmazonAsinCoverUrlAsync(asin, cancellationToken);
            if (asinCover is not null)
            {
                for (var i = 0; i < results.Count; i++)
                {
                    if (string.IsNullOrEmpty(results[i].CoverUrl))
                    {
                        results[i] = results[i] with { CoverUrl = asinCover, Asin = results[i].Asin ?? asin };
                    }
                }
            }
        }

        if (config.EnableCache)
        {
            var ttl = results.Count > 0
                ? TimeSpan.FromDays(Math.Max(1, config.CacheLifetimeDays))
                : TimeSpan.FromHours(Math.Max(1, config.CacheNotFoundLifetimeHours));
            _cache[cacheKey] = new CacheEntry(results, DateTimeOffset.UtcNow.Add(ttl));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<string?> ResolveAmazonAsinCoverUrlAsync(string asin, CancellationToken cancellationToken)
    {
        var normalizedAsin = AsinExtractor.ExtractAsin(asin);
        if (normalizedAsin is null)
        {
            return null;
        }

        var config = _configProvider();
        var primary = BuildAmazonAsinCoverUrl(normalizedAsin, config.Storefront);
        if (await IsRealAmazonCoverAsync(primary, cancellationToken))
        {
            return primary;
        }

        var fallbackStorefront = config.Storefront == KindleStorefront.Japan
            ? KindleStorefront.UnitedStates
            : KindleStorefront.Japan;
        var secondary = BuildAmazonAsinCoverUrl(normalizedAsin, fallbackStorefront);
        if (await IsRealAmazonCoverAsync(secondary, cancellationToken))
        {
            return secondary;
        }

        return null;
    }

    /// <summary>
    /// Parses an OpenBD JSON payload into a <see cref="BookCatalogEntry"/>.
    /// </summary>
    /// <param name="json">Raw JSON array from OpenBD.</param>
    /// <returns>Parsed entry, or <c>null</c> when OpenBD returns <c>[null]</c>.</returns>
    public static BookCatalogEntry? ParseOpenBdResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
        {
            return null;
        }

        var first = doc.RootElement[0];
        if (first.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!first.TryGetProperty("summary", out var summary) || summary.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var title = GetString(summary, "title");
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var rawAuthor = GetString(summary, "author");
        var authors = BookTextNormalizer.ParseAuthors(rawAuthor, title);
        var publisher = GetString(summary, "publisher");
        var series = GetString(summary, "series");
        var isbn = GetString(summary, "isbn");
        var cover = GetString(summary, "cover");
        var pubDate = ParseFlexibleDate(GetString(summary, "pubdate"));
        string? overview = null;
        string? sortTitle = null;

        if (first.TryGetProperty("onix", out var onix) && onix.ValueKind == JsonValueKind.Object)
        {
            if (onix.TryGetProperty("DescriptiveDetail", out var dd)
                && dd.TryGetProperty("TitleDetail", out var td)
                && td.TryGetProperty("TitleElement", out var te)
                && te.TryGetProperty("TitleText", out var tt))
            {
                sortTitle = GetString(tt, "collationkey");
            }

            if (onix.TryGetProperty("CollateralDetail", out var cd)
                && cd.TryGetProperty("TextContent", out var tc)
                && tc.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in tc.EnumerateArray())
                {
                    var text = GetString(item, "Text");
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        overview = BookTextNormalizer.CollapseSpaces(text);
                        break;
                    }
                }
            }
        }

        return new BookCatalogEntry
        {
            Source = "OpenBD",
            Title = title,
            SortTitle = sortTitle,
            Authors = authors,
            Publisher = publisher,
            SeriesName = string.IsNullOrWhiteSpace(series) ? null : series,
            Overview = overview,
            PublishedDate = pubDate,
            Isbn = isbn,
            CoverUrl = string.IsNullOrWhiteSpace(cover) ? null : cover,
        };
    }

    /// <summary>
    /// Parses a Google Books Volumes JSON payload into <see cref="BookCatalogEntry"/> records.
    /// </summary>
    /// <param name="json">Raw Google Books response JSON.</param>
    /// <returns>List of parsed entries.</returns>
    public static IReadOnlyList<BookCatalogEntry> ParseGoogleBooksResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var results = new List<BookCatalogEntry>();
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("volumeInfo", out var info) || info.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var title = GetString(info, "title");
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var authors = new List<string>();
            if (info.TryGetProperty("authors", out var authorsEl) && authorsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in authorsEl.EnumerateArray())
                {
                    if (a.ValueKind == JsonValueKind.String)
                    {
                        authors.AddRange(BookTextNormalizer.ParseAuthors(a.GetString(), title));
                    }
                }
            }

            var genres = new List<string>();
            if (info.TryGetProperty("categories", out var catEl) && catEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in catEl.EnumerateArray())
                {
                    var val = c.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(val))
                    {
                        genres.Add(val);
                    }
                }
            }

            string? isbn = null;
            if (info.TryGetProperty("industryIdentifiers", out var idsEl) && idsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var idObj in idsEl.EnumerateArray())
                {
                    var idVal = GetString(idObj, "identifier");
                    var extracted = AsinExtractor.ExtractIsbn(idVal);
                    if (extracted is not null)
                    {
                        isbn = extracted;
                        if (extracted.Length == 13)
                        {
                            break;
                        }
                    }
                }
            }

            string? cover = null;
            if (info.TryGetProperty("imageLinks", out var links) && links.ValueKind == JsonValueKind.Object)
            {
                cover = GetString(links, "extraLarge")
                    ?? GetString(links, "large")
                    ?? GetString(links, "medium")
                    ?? GetString(links, "thumbnail");
                if (cover is not null && cover.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                {
                    cover = string.Concat("https://", cover.AsSpan("http://".Length));
                }
            }

            results.Add(new BookCatalogEntry
            {
                Source = "GoogleBooks",
                Title = title,
                Authors = authors.Distinct(StringComparer.Ordinal).ToList(),
                Publisher = GetString(info, "publisher"),
                Overview = GetString(info, "description"),
                PublishedDate = ParseFlexibleDate(GetString(info, "publishedDate")),
                Genres = genres,
                Isbn = isbn,
                CoverUrl = cover,
            });
        }

        return results;
    }

    /// <summary>
    /// Parses a National Diet Library (NDL) OpenSearch RSS/XML response.
    /// </summary>
    /// <param name="xml">Raw RSS/XML response text.</param>
    /// <returns>List of parsed entries.</returns>
    public static IReadOnlyList<BookCatalogEntry> ParseNdlOpenSearchResponse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var results = new List<BookCatalogEntry>();

        foreach (var item in doc.Descendants().Where(e => e.Name.LocalName == "item"))
        {
            var title = item.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var rawAuthors = item.Elements()
                .Where(e => e.Name.LocalName is "author" or "creator")
                .Select(e => e.Value.Trim())
                .Where(v => v.Length > 0);
            var authors = rawAuthors
                .SelectMany(a => BookTextNormalizer.ParseAuthors(a, title))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var publisher = item.Elements().FirstOrDefault(e => e.Name.LocalName == "publisher")?.Value.Trim();
            var pubDate = ParseFlexibleDate(item.Elements().FirstOrDefault(e => e.Name.LocalName == "issued")?.Value.Trim());
            var isbn = AsinExtractor.FirstIsbn(
                item.Elements()
                    .Where(e => e.Name.LocalName == "identifier")
                    .Select(e => e.Value));

            results.Add(new BookCatalogEntry
            {
                Source = "NDL",
                Title = title,
                Authors = authors,
                Publisher = string.IsNullOrWhiteSpace(publisher) ? null : publisher,
                PublishedDate = pubDate,
                Isbn = isbn,
            });
        }

        return results;
    }

    /// <summary>
    /// Parses a Rakuten Books API JSON response.
    /// </summary>
    /// <param name="json">Raw JSON response text.</param>
    /// <returns>List of parsed entries.</returns>
    public static IReadOnlyList<BookCatalogEntry> ParseRakutenBooksResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var results = new List<BookCatalogEntry>();
        foreach (var wrapper in items.EnumerateArray())
        {
            var item = wrapper.TryGetProperty("Item", out var inner) ? inner : wrapper;
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var title = GetString(item, "title");
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var authors = BookTextNormalizer.ParseAuthors(GetString(item, "author"), title);
            var cover = GetString(item, "largeImageUrl") ?? GetString(item, "mediumImageUrl");
            if (cover is not null)
            {
                var qIdx = cover.IndexOf('?', StringComparison.Ordinal);
                if (qIdx > 0)
                {
                    cover = cover[..qIdx];
                }
            }

            results.Add(new BookCatalogEntry
            {
                Source = "RakutenBooks",
                Title = title,
                SortTitle = GetString(item, "titleKana"),
                Authors = authors,
                Publisher = GetString(item, "publisherName"),
                SeriesName = GetString(item, "seriesName"),
                Overview = GetString(item, "itemCaption"),
                PublishedDate = ParseFlexibleDate(GetString(item, "salesDate")),
                Isbn = AsinExtractor.ExtractIsbn(GetString(item, "isbn")),
                CoverUrl = cover,
            });
        }

        return results;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _throttleLock.Dispose();
    }

    private async Task<BookCatalogEntry?> FetchOpenBdAsync(string isbn, CancellationToken cancellationToken)
    {
        var url = $"https://api.openbd.jp/v1/get?isbn={Uri.EscapeDataString(isbn)}";
        var body = await SendThrottledGetAsync("OpenBD", url, cancellationToken);
        return body is null ? null : ParseOpenBdResponse(body);
    }

    private async Task<IReadOnlyList<BookCatalogEntry>> FetchGoogleBooksAsync(
        PluginConfiguration config,
        string? isbn,
        string? title,
        string? author,
        CancellationToken cancellationToken)
    {
        var queryParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(isbn))
        {
            queryParts.Add($"isbn:{isbn}");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(title))
            {
                queryParts.Add($"intitle:{BookTextNormalizer.StripPublisherSuffixes(title)}");
            }

            if (!string.IsNullOrWhiteSpace(author))
            {
                queryParts.Add($"inauthor:{author}");
            }
        }

        if (queryParts.Count == 0)
        {
            return [];
        }

        var lang = config.Storefront == KindleStorefront.Japan ? "ja" : "en";
        var url = $"https://www.googleapis.com/books/v1/volumes?maxResults=5&langRestrict={lang}&q={Uri.EscapeDataString(string.Join('+', queryParts))}";
        if (!string.IsNullOrWhiteSpace(config.GoogleBooksApiKey))
        {
            url = string.Concat(url, "&key=", Uri.EscapeDataString(config.GoogleBooksApiKey.Trim()));
        }

        var body = await SendThrottledGetAsync("GoogleBooks", url, cancellationToken);
        return body is null ? [] : ParseGoogleBooksResponse(body);
    }

    private async Task<IReadOnlyList<BookCatalogEntry>> FetchNdlAsync(
        string? isbn,
        string? title,
        string? author,
        CancellationToken cancellationToken)
    {
        var query = new List<string> { "cnt=5" };
        if (!string.IsNullOrWhiteSpace(isbn))
        {
            query.Add($"isbn={Uri.EscapeDataString(isbn)}");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(title))
            {
                query.Add($"title={Uri.EscapeDataString(BookTextNormalizer.StripPublisherSuffixes(title))}");
            }

            if (!string.IsNullOrWhiteSpace(author))
            {
                query.Add($"creator={Uri.EscapeDataString(author)}");
            }
        }

        var url = $"https://ndlsearch.ndl.go.jp/api/opensearch?{string.Join('&', query)}";
        var body = await SendThrottledGetAsync("NDL", url, cancellationToken);
        return body is null ? [] : ParseNdlOpenSearchResponse(body);
    }

    private async Task<IReadOnlyList<BookCatalogEntry>> FetchRakutenBooksAsync(
        string applicationId,
        string? isbn,
        string? title,
        string? author,
        CancellationToken cancellationToken)
    {
        var query = new List<string>
        {
            "format=json",
            "hits=5",
            $"applicationId={Uri.EscapeDataString(applicationId.Trim())}",
        };

        if (!string.IsNullOrWhiteSpace(isbn))
        {
            query.Add($"isbn={Uri.EscapeDataString(isbn)}");
        }
        else if (!string.IsNullOrWhiteSpace(title))
        {
            query.Add($"title={Uri.EscapeDataString(BookTextNormalizer.StripPublisherSuffixes(title))}");
            if (!string.IsNullOrWhiteSpace(author))
            {
                query.Add($"author={Uri.EscapeDataString(author)}");
            }
        }
        else
        {
            return [];
        }

        var url = $"https://app.rakuten.co.jp/services/api/BooksBook/Search/20170404?{string.Join('&', query)}";
        var body = await SendThrottledGetAsync("RakutenBooks", url, cancellationToken);
        return body is null ? [] : ParseRakutenBooksResponse(body);
    }

    private async Task<bool> IsRealAmazonCoverAsync(string url, CancellationToken cancellationToken)
    {
        if (IsInCooldown("AmazonCoverCdn"))
        {
            return false;
        }

        try
        {
            await WaitForThrottleSlotAsync(cancellationToken);
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                RegisterCooldown("AmazonCoverCdn", TimeSpan.FromMinutes(2));
                return false;
            }

            if (!resp.IsSuccessStatusCode)
            {
                return false;
            }

            var mediaType = resp.Content.Headers.ContentType?.MediaType;
            var contentLength = resp.Content.Headers.ContentLength;

            // Amazon returns a 43-byte 1x1 GIF placeholder when no cover exists for an ASIN.
            if (string.Equals(mediaType, "image/gif", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (contentLength.HasValue && contentLength.Value < 1000)
            {
                return false;
            }

            return mediaType is not null && mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task<string?> SendThrottledGetAsync(string source, string url, CancellationToken cancellationToken)
    {
        if (IsInCooldown(source))
        {
            return null;
        }

        try
        {
            await WaitForThrottleSlotAsync(cancellationToken);
            using var resp = await _httpClient.GetAsync(url, cancellationToken);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                RegisterCooldown(source, TimeSpan.FromMinutes(2));
                _logger.LogWarning("Catalog source {Source} returned HTTP 429; cooling down for 2 minutes", source);
                return null;
            }

            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            return await resp.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogDebug(ex, "HTTP error querying {Source}", source);
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task WaitForThrottleSlotAsync(CancellationToken cancellationToken)
    {
        var interval = TimeSpan.FromMilliseconds(Math.Max(0, _configProvider().RequestIntervalMilliseconds));
        await _throttleLock.WaitAsync(cancellationToken);
        try
        {
            var elapsed = DateTimeOffset.UtcNow - _lastRequestAt;
            if (elapsed < interval)
            {
                await Task.Delay(interval - elapsed, cancellationToken);
            }

            _lastRequestAt = DateTimeOffset.UtcNow;
        }
        finally
        {
            _throttleLock.Release();
        }
    }

    private bool IsInCooldown(string source)
    {
        return _cooldownUntil.TryGetValue(source, out var until) && DateTimeOffset.UtcNow < until;
    }

    private void RegisterCooldown(string source, TimeSpan duration)
    {
        _cooldownUntil[source] = DateTimeOffset.UtcNow.Add(duration);
    }

    private bool TryGetCached(string key, out IReadOnlyList<BookCatalogEntry> value)
    {
        if (_cache.TryGetValue(key, out var entry) && DateTimeOffset.UtcNow < entry.ExpiresAt)
        {
            value = entry.Entries;
            return true;
        }

        value = [];
        return false;
    }

    private static string? GetString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var val = prop.GetString()?.Trim();
        return string.IsNullOrEmpty(val) ? null : val;
    }

    private static DateTime? ParseFlexibleDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 8 && int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            if (DateTime.TryParseExact(trimmed, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var ymd))
            {
                return ymd;
            }
        }

        // Japanese dates such as "2023年04月12日"
        var normalized = trimmed
            .Replace("年", "-", StringComparison.Ordinal)
            .Replace("月", "-", StringComparison.Ordinal)
            .Replace("日", string.Empty, StringComparison.Ordinal)
            .Trim('-');

        if (DateTime.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            return parsed;
        }

        if (trimmed.Length >= 4 && int.TryParse(trimmed[..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var year) && year >= 1900 && year <= 2100)
        {
            return new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        }

        return null;
    }

    private sealed record CacheEntry(IReadOnlyList<BookCatalogEntry> Entries, DateTimeOffset ExpiresAt);
}

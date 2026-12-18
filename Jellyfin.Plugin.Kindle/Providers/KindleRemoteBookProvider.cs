using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Kindle.Catalog;
using Jellyfin.Plugin.Kindle.Configuration;
using Jellyfin.Plugin.Kindle.ExternalIds;
using Jellyfin.Plugin.Kindle.Normalization;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Kindle.Providers;

/// <summary>
/// Enriches Jellyfin <see cref="Book"/> items using OpenBD, Rakuten Books, Google Books, and NDL OpenSearch.
/// </summary>
public class KindleRemoteBookProvider : IRemoteMetadataProvider<Book, BookInfo>, IHasOrder
{
    private readonly IBookCatalog _catalog;
    private readonly HttpClient _httpClient;
    private readonly ILogger<KindleRemoteBookProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="KindleRemoteBookProvider"/> class.
    /// </summary>
    /// <param name="catalog">Book catalog client.</param>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="logger">Logger instance.</param>
    public KindleRemoteBookProvider(
        IBookCatalog catalog,
        IHttpClientFactory httpClientFactory,
        ILogger<KindleRemoteBookProvider> logger)
    {
        _catalog = catalog;
        _httpClient = httpClientFactory.CreateClient(NamedClient.Default);
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => PluginConstants.ProviderName;

    /// <inheritdoc />
    public int Order => 2;

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => _httpClient.GetAsync(new Uri(url), cancellationToken);

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(
        BookInfo searchInfo,
        CancellationToken cancellationToken)
    {
        var isbn = searchInfo.GetProviderId(ProviderKeys.Isbn)
            ?? AsinExtractor.ExtractIsbn(searchInfo.Path)
            ?? AsinExtractor.ExtractIsbn(searchInfo.Name);
        var asin = searchInfo.GetProviderId(ProviderKeys.KindleAsin)
            ?? AsinExtractor.ExtractAsin(searchInfo.Path)
            ?? AsinExtractor.ExtractAsin(searchInfo.Name);

        var entries = await _catalog.SearchAsync(isbn, asin, searchInfo.Name, null, cancellationToken);
        return entries.Select(ToSearchResult).ToList();
    }

    /// <inheritdoc />
    public async Task<MetadataResult<Book>> GetMetadata(BookInfo info, CancellationToken cancellationToken)
    {
        var isbn = info.GetProviderId(ProviderKeys.Isbn)
            ?? AsinExtractor.ExtractIsbn(info.Path)
            ?? AsinExtractor.ExtractIsbn(info.Name);
        var asin = info.GetProviderId(ProviderKeys.KindleAsin)
            ?? AsinExtractor.ExtractAsin(info.Path)
            ?? AsinExtractor.ExtractAsin(info.Name);

        var entries = await _catalog.SearchAsync(isbn, asin, info.Name, null, cancellationToken);
        if (entries.Count == 0)
        {
            _logger.LogDebug("No remote book metadata found for {Name}", info.Name);
            return new MetadataResult<Book> { HasMetadata = false };
        }

        var entry = entries[0];
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var displayTitle = config.EnableJapaneseNormalization
            ? BookTextNormalizer.StripPublisherSuffixes(entry.Title)
            : BookTextNormalizer.CollapseSpaces(entry.Title);

        var seriesName = config.EnableJapaneseNormalization
            ? BookTextNormalizer.InferSeriesName(string.IsNullOrWhiteSpace(entry.SeriesName) ? entry.Title : entry.SeriesName)
            : entry.SeriesName;

        var volumeIndex = entry.VolumeIndex
            ?? (config.EnableJapaneseNormalization ? BookTextNormalizer.InferVolumeNumber(entry.Title) : null);

        var book = new Book
        {
            Name = displayTitle.Length > 0 ? displayTitle : entry.Title,
            OriginalTitle = entry.Title,
            ForcedSortName = entry.SortTitle,
            SeriesName = string.IsNullOrWhiteSpace(seriesName) ? null : seriesName,
            IndexNumber = volumeIndex,
            Overview = entry.Overview,
        };

        if (entry.PublishedDate is { } published)
        {
            book.PremiereDate = published;
            book.ProductionYear = published.Year;
        }

        if (!string.IsNullOrWhiteSpace(entry.Publisher))
        {
            book.AddStudio(entry.Publisher);
        }

        var imprint = BookTextNormalizer.ExtractImprint(entry.Title);
        if (!string.IsNullOrWhiteSpace(imprint))
        {
            book.AddGenre(imprint);
        }

        foreach (var genre in entry.Genres)
        {
            book.AddGenre(genre);
        }

        var resolvedAsin = entry.Asin ?? asin;
        if (!string.IsNullOrEmpty(resolvedAsin))
        {
            book.SetProviderId(ProviderKeys.KindleAsin, resolvedAsin);
        }

        var resolvedIsbn = entry.Isbn ?? isbn;
        if (!string.IsNullOrEmpty(resolvedIsbn))
        {
            book.SetProviderId(ProviderKeys.Isbn, resolvedIsbn);
        }

        var result = new MetadataResult<Book>
        {
            Item = book,
            HasMetadata = true,
        };

        foreach (var author in entry.Authors)
        {
            result.AddPerson(new PersonInfo
            {
                Name = author,
                Type = PersonKind.Author,
            });
        }

        return result;
    }

    private static RemoteSearchResult ToSearchResult(BookCatalogEntry entry)
    {
        var result = new RemoteSearchResult
        {
            Name = BookTextNormalizer.StripPublisherSuffixes(entry.Title),
            Overview = entry.Overview,
            ImageUrl = entry.CoverUrl,
            PremiereDate = entry.PublishedDate,
            ProductionYear = entry.PublishedDate?.Year,
            SearchProviderName = PluginConstants.ProviderName,
        };

        if (!string.IsNullOrEmpty(entry.Asin))
        {
            result.SetProviderId(ProviderKeys.KindleAsin, entry.Asin);
        }

        if (!string.IsNullOrEmpty(entry.Isbn))
        {
            result.SetProviderId(ProviderKeys.Isbn, entry.Isbn);
        }

        return result;
    }
}

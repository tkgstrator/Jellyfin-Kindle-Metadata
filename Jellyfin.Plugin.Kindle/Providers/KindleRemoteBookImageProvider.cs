using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Kindle.Catalog;
using Jellyfin.Plugin.Kindle.Configuration;
using Jellyfin.Plugin.Kindle.ExternalIds;
using Jellyfin.Plugin.Kindle.Normalization;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.Kindle.Providers;

/// <summary>
/// Supplies high-resolution book covers from Amazon's ASIN Image CDN and remote book catalogs.
/// </summary>
public class KindleRemoteBookImageProvider : IRemoteImageProvider, IHasOrder
{
    private readonly IBookCatalog _catalog;
    private readonly HttpClient _httpClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="KindleRemoteBookImageProvider"/> class.
    /// </summary>
    /// <param name="catalog">Book catalog client.</param>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    public KindleRemoteBookImageProvider(
        IBookCatalog catalog,
        IHttpClientFactory httpClientFactory)
    {
        _catalog = catalog;
        _httpClient = httpClientFactory.CreateClient(NamedClient.Default);
    }

    /// <inheritdoc />
    public string Name => PluginConstants.ProviderName;

    /// <inheritdoc />
    public int Order => 2;

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is Book;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => [ImageType.Primary];

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => _httpClient.GetAsync(new Uri(url), cancellationToken);

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
    {
        if (item is not Book book)
        {
            return [];
        }

        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var images = new List<RemoteImageInfo>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var asin = book.GetProviderId(ProviderKeys.KindleAsin)
            ?? AsinExtractor.ExtractAsin(book.Path)
            ?? AsinExtractor.ExtractAsin(book.Name);

        if (config.EnableAmazonAsinCoverCdn && !string.IsNullOrEmpty(asin))
        {
            var asinCoverUrl = await _catalog.ResolveAmazonAsinCoverUrlAsync(asin, cancellationToken);
            if (!string.IsNullOrEmpty(asinCoverUrl) && seenUrls.Add(asinCoverUrl))
            {
                images.Add(new RemoteImageInfo
                {
                    ProviderName = Name,
                    Url = asinCoverUrl,
                    Type = ImageType.Primary,
                });
            }
        }

        var isbn = book.GetProviderId(ProviderKeys.Isbn)
            ?? AsinExtractor.ExtractIsbn(book.Path);

        var entries = await _catalog.SearchAsync(isbn, asin, book.Name, null, cancellationToken);
        foreach (var entry in entries)
        {
            if (!string.IsNullOrEmpty(entry.CoverUrl) && seenUrls.Add(entry.CoverUrl))
            {
                images.Add(new RemoteImageInfo
                {
                    ProviderName = Name,
                    Url = entry.CoverUrl,
                    Type = ImageType.Primary,
                });
            }
        }

        return images;
    }
}

using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.Kindle.ExternalIds;

/// <summary>
/// External ID mapping a Jellyfin <see cref="Book"/> to its Amazon/Kindle ASIN.
/// </summary>
public class KindleAsinExternalId : IExternalId
{
    /// <inheritdoc />
    public string ProviderName => "Kindle";

    /// <inheritdoc />
    public string Key => ProviderKeys.KindleAsin;

    /// <inheritdoc />
    public ExternalIdMediaType? Type => ExternalIdMediaType.Book;

    /// <inheritdoc />
    public bool Supports(IHasProviderIds item) => item is Book;
}

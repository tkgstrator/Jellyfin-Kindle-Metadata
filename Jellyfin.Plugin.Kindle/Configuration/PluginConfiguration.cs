using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Kindle.Configuration;

/// <summary>
/// Preferred Kindle storefront region.
/// </summary>
public enum KindleStorefront
{
    /// <summary>
    /// Japan (amazon.co.jp / .09. cover CDN).
    /// </summary>
    Japan = 0,

    /// <summary>
    /// United States (amazon.com / .01. cover CDN).
    /// </summary>
    UnitedStates = 1,
}

/// <summary>
/// Persistent configuration for the Kindle Books metadata plugin.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfiguration"/> class.
    /// </summary>
    public PluginConfiguration()
    {
        Storefront = KindleStorefront.Japan;
        EnableLocalEpubExtraction = true;
        EnableJapaneseNormalization = true;
        EnableAmazonAsinCoverCdn = true;
        EnableOpenBd = true;
        EnableGoogleBooks = true;
        EnableNdlSearch = true;
        GoogleBooksApiKey = string.Empty;
        RakutenApplicationId = string.Empty;
        RequestIntervalMilliseconds = 600;
        EnableCache = true;
        CacheLifetimeDays = 14;
        CacheNotFoundLifetimeHours = 24;
    }

    /// <summary>
    /// Gets or sets the preferred Amazon/Kindle storefront.
    /// </summary>
    public KindleStorefront Storefront { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether embedded EPUB OPF metadata and covers should be extracted locally.
    /// </summary>
    public bool EnableLocalEpubExtraction { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Japanese publisher suffixes, co-authors, and series/volume titles should be normalized.
    /// </summary>
    public bool EnableJapaneseNormalization { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether high-resolution cover lookup via Amazon ASIN Image CDN is enabled.
    /// </summary>
    public bool EnableAmazonAsinCoverCdn { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether OpenBD ISBN lookup is enabled.
    /// </summary>
    public bool EnableOpenBd { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Google Books lookup is enabled.
    /// </summary>
    public bool EnableGoogleBooks { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether National Diet Library (NDL) OpenSearch lookup is enabled.
    /// </summary>
    public bool EnableNdlSearch { get; set; }

    /// <summary>
    /// Gets or sets an optional Google Books API key for higher rate limits.
    /// </summary>
    public string GoogleBooksApiKey { get; set; }

    /// <summary>
    /// Gets or sets an optional Rakuten Books Application ID.
    /// </summary>
    public string RakutenApplicationId { get; set; }

    /// <summary>
    /// Gets or sets the minimum delay in milliseconds between remote catalog requests.
    /// </summary>
    public int RequestIntervalMilliseconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether catalog responses are cached on disk and in memory.
    /// </summary>
    public bool EnableCache { get; set; }

    /// <summary>
    /// Gets or sets the number of days a positive catalog entry is cached.
    /// </summary>
    public int CacheLifetimeDays { get; set; }

    /// <summary>
    /// Gets or sets the number of hours a not-found catalog lookup is cached.
    /// </summary>
    public int CacheNotFoundLifetimeHours { get; set; }
}

namespace Jellyfin.Plugin.Kindle.ExternalIds;

/// <summary>
/// Provider identifier keys stored in Jellyfin's <c>ProviderIds</c> dictionary.
/// </summary>
public static class ProviderKeys
{
    /// <summary>
    /// Amazon / Kindle ASIN key (e.g. <c>B0C42LDDR3</c>).
    /// </summary>
    public const string KindleAsin = "KindleAsin";

    /// <summary>
    /// ISBN-13 / ISBN-10 key.
    /// </summary>
    public const string Isbn = "Isbn";
}

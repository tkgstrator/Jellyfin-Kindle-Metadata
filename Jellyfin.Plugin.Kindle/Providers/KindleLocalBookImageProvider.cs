using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Kindle.Configuration;
using Jellyfin.Plugin.Kindle.Local;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.Kindle.Providers;

/// <summary>
/// Extracts embedded cover artwork directly from <c>.epub</c> archives when Jellyfin's built-in scanner misses it.
/// </summary>
public class KindleLocalBookImageProvider : IDynamicImageProvider, IHasOrder
{
    private readonly EpubMetadataReader _epubReader;

    /// <summary>
    /// Initializes a new instance of the <see cref="KindleLocalBookImageProvider"/> class.
    /// </summary>
    /// <param name="epubReader">EPUB metadata/cover reader.</param>
    public KindleLocalBookImageProvider(EpubMetadataReader epubReader)
    {
        _epubReader = epubReader;
    }

    /// <inheritdoc />
    public string Name => PluginConstants.ProviderName;

    /// <inheritdoc />
    public int Order => 1;

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is Book;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => [ImageType.Primary];

    /// <inheritdoc />
    public Task<DynamicImageResponse> GetImage(BaseItem item, ImageType type, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        if (!config.EnableLocalEpubExtraction || type != ImageType.Primary || item is not Book book)
        {
            return Task.FromResult(new DynamicImageResponse { HasImage = false });
        }

        var cover = _epubReader.ExtractCoverImage(book.Path);
        if (cover is null)
        {
            return Task.FromResult(new DynamicImageResponse { HasImage = false });
        }

        var format = cover.Value.Extension switch
        {
            ".png" => ImageFormat.Png,
            ".webp" => ImageFormat.Webp,
            _ => ImageFormat.Jpg,
        };

        var response = new DynamicImageResponse
        {
            HasImage = true,
            Format = format,
            Stream = new MemoryStream(cover.Value.Data, writable: false),
            Protocol = MediaBrowser.Model.MediaInfo.MediaProtocol.File,
        };

        return Task.FromResult(response);
    }
}

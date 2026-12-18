using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Kindle.Configuration;
using Jellyfin.Plugin.Kindle.ExternalIds;
using Jellyfin.Plugin.Kindle.Local;
using Jellyfin.Plugin.Kindle.Normalization;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Kindle.Providers;

/// <summary>
/// Extracts local metadata from embedded EPUB OPF manifests, Calibre sidecar <c>metadata.opf</c> files,
/// and path/filename Kindle ASIN hints, normalizing Japanese series names, volume numbers, imprints, and co-authors.
/// </summary>
public class KindleLocalBookProvider : ILocalMetadataProvider<Book>, IHasOrder
{
    private readonly EpubMetadataReader _epubReader;
    private readonly ILogger<KindleLocalBookProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="KindleLocalBookProvider"/> class.
    /// </summary>
    /// <param name="epubReader">EPUB/OPF reader.</param>
    /// <param name="logger">Logger instance.</param>
    public KindleLocalBookProvider(
        EpubMetadataReader epubReader,
        ILogger<KindleLocalBookProvider> logger)
    {
        _epubReader = epubReader;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => PluginConstants.ProviderName;

    /// <inheritdoc />
    public int Order => 1;

    /// <inheritdoc />
    public Task<MetadataResult<Book>> GetMetadata(
        ItemInfo info,
        IDirectoryService directoryService,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var epubMeta = config.EnableLocalEpubExtraction
            ? _epubReader.ReadFromBookPath(info.Path)
            : null;

        var rawTitle = epubMeta?.Title;
        if (string.IsNullOrWhiteSpace(rawTitle) && !string.IsNullOrEmpty(info.Path))
        {
            rawTitle = Path.GetFileNameWithoutExtension(info.Path);
        }

        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return Task.FromResult(new MetadataResult<Book> { HasMetadata = false });
        }

        var book = BuildBook(rawTitle, epubMeta, info.Path, config, out var authors);
        var result = new MetadataResult<Book>
        {
            Item = book,
            HasMetadata = true,
        };

        foreach (var author in authors)
        {
            result.AddPerson(new PersonInfo
            {
                Name = author,
                Type = PersonKind.Author,
            });
        }

        _logger.LogDebug("Extracted local Kindle metadata for {Title} ({AuthorCount} authors)", book.Name, authors.Count);
        return Task.FromResult(result);
    }

    /// <summary>
    /// Builds a normalized Jellyfin <see cref="Book"/> entity from extracted OPF data and file path hints.
    /// </summary>
    /// <param name="rawTitle">Raw title from OPF or filename.</param>
    /// <param name="epubMeta">Optional parsed OPF metadata.</param>
    /// <param name="bookPath">Optional file path.</param>
    /// <param name="config">Active plugin configuration.</param>
    /// <param name="authors">Outputs normalized distinct author names.</param>
    /// <returns>Populated <see cref="Book"/> instance.</returns>
    internal static Book BuildBook(
        string rawTitle,
        EpubMetadata? epubMeta,
        string? bookPath,
        PluginConfiguration config,
        out IReadOnlyList<string> authors)
    {
        var displayTitle = config.EnableJapaneseNormalization
            ? BookTextNormalizer.StripPublisherSuffixes(rawTitle)
            : BookTextNormalizer.CollapseSpaces(rawTitle);

        var rawSeries = epubMeta?.SeriesName;
        var seriesName = config.EnableJapaneseNormalization
            ? BookTextNormalizer.InferSeriesName(string.IsNullOrWhiteSpace(rawSeries) ? rawTitle : rawSeries)
            : (string.IsNullOrWhiteSpace(rawSeries) ? null : BookTextNormalizer.CollapseSpaces(rawSeries));

        var volumeIndex = epubMeta?.VolumeIndex
            ?? (config.EnableJapaneseNormalization ? BookTextNormalizer.InferVolumeNumber(rawTitle) : null);

        var parsedAuthors = new List<string>();
        var seenAuthorKeys = new HashSet<string>(StringComparer.Ordinal);
        if (epubMeta is not null)
        {
            foreach (var rawAuthor in epubMeta.Authors)
            {
                var split = config.EnableJapaneseNormalization
                    ? BookTextNormalizer.ParseAuthors(rawAuthor, rawTitle)
                    : [BookTextNormalizer.CollapseSpaces(rawAuthor)];
                foreach (var a in split)
                {
                    if (a.Length > 0 && seenAuthorKeys.Add(BookTextNormalizer.AuthorGroupingKey(a)))
                    {
                        parsedAuthors.Add(a);
                    }
                }
            }
        }

        authors = parsedAuthors;

        var book = new Book
        {
            Name = displayTitle.Length > 0 ? displayTitle : rawTitle,
            OriginalTitle = rawTitle,
            SeriesName = string.IsNullOrWhiteSpace(seriesName) ? null : seriesName,
            IndexNumber = volumeIndex,
            Overview = epubMeta?.Description,
        };

        if (epubMeta?.PublishedDate is { } published)
        {
            book.PremiereDate = published;
            book.ProductionYear = published.Year;
        }

        if (!string.IsNullOrWhiteSpace(epubMeta?.Publisher))
        {
            book.AddStudio(BookTextNormalizer.CollapseSpaces(epubMeta.Publisher));
        }

        var imprint = BookTextNormalizer.ExtractImprint(rawTitle);
        if (!string.IsNullOrWhiteSpace(imprint))
        {
            book.AddGenre(imprint);
        }

        if (epubMeta is not null)
        {
            foreach (var subject in epubMeta.Subjects)
            {
                var cleanedSubject = BookTextNormalizer.CollapseSpaces(subject);
                if (cleanedSubject.Length > 0)
                {
                    book.AddGenre(cleanedSubject);
                }
            }
        }

        var asin = epubMeta?.Asin ?? AsinExtractor.ExtractAsin(bookPath) ?? AsinExtractor.ExtractAsin(rawTitle);
        if (!string.IsNullOrEmpty(asin))
        {
            book.SetProviderId(ProviderKeys.KindleAsin, asin);
        }

        var isbn = epubMeta?.Isbn ?? AsinExtractor.ExtractIsbn(bookPath);
        if (!string.IsNullOrEmpty(isbn))
        {
            book.SetProviderId(ProviderKeys.Isbn, isbn);
        }

        return book;
    }
}

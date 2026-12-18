using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Kindle.Normalization;

/// <summary>
/// Normalizes Japanese and English book titles, series names, volume numbers, imprints, and co-authors.
/// </summary>
public static partial class BookTextNormalizer
{
    private static readonly HashSet<string> IgnoredTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "books", "book", "manga", "comics", "comic", "media",
        "data", "library", "calibre", "kindle", "ebooks", "ebook", "novels",
        "kfx", "epub", "cbz", "cbr", "pdf", "zip", "mobi", "azw3",
        "著者不明", "作者不明", "unknown", "various", "anthology",
    };

    private static readonly string[] TitleMarkers =
    [
        "月号", "[雑誌]", "【", "】", "complete版", "e-color", "vol.", "フルカラー",
    ];

    private static readonly char[] CoAuthorSeparators = [',', '、', '，', '+', '＋', '/', '／'];

    [GeneratedRegex(@"第\s*\d+\s*[話巻]", RegexOptions.CultureInvariant)]
    private static partial Regex EpisodeMarkerRegex();

    [GeneratedRegex(@"\s*[\(（][^)）]*[\)）]\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingParensRegex();

    [GeneratedRegex(@"\s*[-–—]?\s*\[[A-Z0-9]{6,}\]\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingBracketIdRegex();

    [GeneratedRegex(@"\s*【[^】]*】\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingSumiBracketRegex();

    [GeneratedRegex(@"\s*[\(（]([^)）]*(?:コミックス|コミック|BOOKS|文庫|新書|単行本|マガジン|ジャンプ|サンデー|チャンピオン|ヤング|電撃|角川|講談社|集英社|小学館|スクウェア|白泉社|秋田書店|芳文社|メディアワークス|将棋|Edition)[^)）]*)[\)）]\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingImprintRegex();

    [GeneratedRegex(@"^(?:第\s*)?\d+\s*[集巻話]\s+", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingVolumePrefixRegex();

    [GeneratedRegex(@"\s*[:：]\s*\d{1,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingColonVolumeRegex();

    [GeneratedRegex(@"\s*(?:第\s*\d+\s*[巻話集]|\d+\s*[巻話集])$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingJapaneseVolumeRegex();

    [GeneratedRegex(@"\s*(?:Vol\.?\s*\d+|v\d+|#\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingEnglishVolumeRegex();

    [GeneratedRegex(@"\s*[\(（\[]\s*\d+(?:\.\d+)?\s*[\)）\]]$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingParenVolumeRegex();

    [GeneratedRegex(@"\s+\d{1,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingBareNumberRegex();

    [GeneratedRegex(@"(?:第\s*|Vol\.?\s*|v|#|[:：]\s*)(\d+)\s*(?:巻|話|集)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VolumeNumberExtractRegex();

    [GeneratedRegex(@"^(\d+)\s*[集巻話]\s+", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingVolumeNumberExtractRegex();

    [GeneratedRegex(@"[\(（\[]\s*(\d+)\s*[\)）\]]$", RegexOptions.CultureInvariant)]
    private static partial Regex ParenVolumeNumberExtractRegex();

    [GeneratedRegex(@"\s+(\d{1,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex BareVolumeNumberExtractRegex();

    /// <summary>
    /// Converts NFD Unicode to NFC and full-width ASCII (<c>Ａ-Ｚ</c>, <c>０-９</c>, <c>　</c>) to half-width
    /// while preserving Japanese kana and kanji unchanged.
    /// </summary>
    /// <param name="input">Raw input text.</param>
    /// <returns>Normalized string.</returns>
    public static string NormalizeFullwidthAscii(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var nfc = input.Normalize(NormalizationForm.FormC);
        var builder = new StringBuilder(nfc.Length);
        foreach (var ch in nfc)
        {
            if (ch == '\u3000')
            {
                builder.Append(' ');
            }
            else if (ch >= '\uFF01' && ch <= '\uFF5E')
            {
                builder.Append((char)(ch - 0xFEE0));
            }
            else
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Collapses full-width and repeated spaces to single half-width spaces.
    /// </summary>
    /// <param name="input">Raw input text.</param>
    /// <returns>Trimmed string with normalized spaces.</returns>
    public static string CollapseSpaces(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var normalized = input.Normalize(NormalizationForm.FormC).Replace('\u3000', ' ');
        var parts = normalized.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }

    /// <summary>
    /// Builds a canonical comparison key for deduplicating authors across spacing, case, NFD, and full-width ASCII variants.
    /// </summary>
    /// <param name="raw">Raw author string.</param>
    /// <returns>Canonical lowercase key without whitespace.</returns>
    public static string AuthorGroupingKey(string raw)
    {
        var normalized = NormalizeFullwidthAscii(raw);
        var builder = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (!char.IsWhiteSpace(ch))
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Extracts the Japanese publisher/imprint name from trailing parentheses (e.g. <c>(まんがタイムKRコミックス)</c>).
    /// </summary>
    /// <param name="title">Raw book title.</param>
    /// <returns>Imprint name, or <c>null</c> if none found.</returns>
    public static string? ExtractImprint(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var match = TrailingImprintRegex().Match(title.Trim());
        if (!match.Success || match.Groups.Count < 2)
        {
            return null;
        }

        var value = CollapseSpaces(match.Groups[1].Value);
        return value.Length == 0 ? null : value;
    }

    /// <summary>
    /// Removes trailing publisher/imprint parentheses, edition brackets, and ASIN suffixes from a book title.
    /// </summary>
    /// <param name="title">Raw book title.</param>
    /// <returns>Cleaned display title.</returns>
    public static string StripPublisherSuffixes(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var current = title.Normalize(NormalizationForm.FormC).Trim();
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var regex in new[] { TrailingBracketIdRegex(), TrailingSumiBracketRegex(), TrailingImprintRegex() })
            {
                var replaced = regex.Replace(current, string.Empty).Trim();
                if (replaced.Length > 0 && replaced.Length < current.Length)
                {
                    current = replaced;
                    changed = true;
                }
            }
        }

        return CollapseSpaces(current);
    }

    /// <summary>
    /// Infers a clean series name by stripping publisher suffixes, leading volume prefixes, and trailing volume indicators.
    /// </summary>
    /// <param name="title">Raw book title or series folder name.</param>
    /// <returns>Clean series name.</returns>
    public static string InferSeriesName(string title)
    {
        var cleaned = StripPublisherSuffixes(title);
        if (cleaned.Length == 0)
        {
            return string.Empty;
        }

        var asciiLeading = NormalizeFullwidthAscii(cleaned);
        var leadingMatch = LeadingVolumePrefixRegex().Match(asciiLeading);
        if (leadingMatch.Success && leadingMatch.Length < cleaned.Length)
        {
            var remainder = cleaned[leadingMatch.Length..].Trim();
            if (remainder.Length > 0)
            {
                cleaned = remainder;
            }
        }

        var ascii = NormalizeFullwidthAscii(cleaned);
        Regex[] trailingPatterns =
        [
            TrailingColonVolumeRegex(),
            TrailingJapaneseVolumeRegex(),
            TrailingEnglishVolumeRegex(),
            TrailingParenVolumeRegex(),
            TrailingBareNumberRegex(),
        ];

        foreach (var regex in trailingPatterns)
        {
            var match = regex.Match(ascii);
            if (match.Success && match.Index > 0 && match.Index <= cleaned.Length)
            {
                var candidate = cleaned[..match.Index].Trim();
                if (candidate.Length > 0)
                {
                    cleaned = candidate;
                    break;
                }
            }
        }

        return CollapseSpaces(cleaned);
    }

    /// <summary>
    /// Infers an integer volume number (<c>IndexNumber</c>) from a book title when present.
    /// </summary>
    /// <param name="title">Raw book title.</param>
    /// <returns>Volume index, or <c>null</c> if none detected.</returns>
    public static int? InferVolumeNumber(string title)
    {
        var cleaned = NormalizeFullwidthAscii(StripPublisherSuffixes(title));
        if (cleaned.Length == 0)
        {
            return null;
        }

        Regex[] patterns =
        [
            LeadingVolumeNumberExtractRegex(),
            VolumeNumberExtractRegex(),
            ParenVolumeNumberExtractRegex(),
            BareVolumeNumberExtractRegex(),
        ];

        foreach (var regex in patterns)
        {
            var match = regex.Match(cleaned);
            if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var vol) && vol > 0)
            {
                return vol;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns <c>true</c> if a token is a generic bucket folder, ASIN, or magazine issue string rather than an author name.
    /// </summary>
    /// <param name="raw">Candidate author token.</param>
    /// <returns><c>true</c> if invalid.</returns>
    public static bool IsInvalidAuthorToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var normalized = NormalizeFullwidthAscii(raw).Trim();
        if (normalized.Length == 0)
        {
            return true;
        }

        var lower = normalized.ToLowerInvariant();
        if (IgnoredTokens.Contains(lower)
            || lower.StartsWith("ku_", StringComparison.Ordinal)
            || lower.StartsWith('_'))
        {
            return true;
        }

        if (AsinExtractor.ExtractAsin(normalized) is { } asin && asin.Equals(normalized, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (TitleMarkers.Any(marker => lower.Contains(marker, StringComparison.Ordinal)))
        {
            return true;
        }

        return EpisodeMarkerRegex().IsMatch(normalized);
    }

    /// <summary>
    /// Splits, cleans, and deduplicates raw author metadata into individual normalized author names.
    /// </summary>
    /// <param name="raw">Raw author string (may contain co-authors or parenthetical notes).</param>
    /// <param name="bookTitle">Optional book title used to reject title-polluted folder names.</param>
    /// <returns>Cleaned list of distinct authors.</returns>
    public static IReadOnlyList<string> ParseAuthors(string? raw, string? bookTitle = null)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var nfc = raw.Normalize(NormalizationForm.FormC).Trim();
        if (IsInvalidAuthorToken(nfc))
        {
            return [];
        }

        if (!string.IsNullOrWhiteSpace(bookTitle))
        {
            var rawKey = AuthorGroupingKey(StripPublisherSuffixes(nfc));
            var titleKey = AuthorGroupingKey(StripPublisherSuffixes(bookTitle));
            var seriesKey = AuthorGroupingKey(InferSeriesName(bookTitle));
            if (rawKey.Length > 0)
            {
                if (string.Equals(rawKey, titleKey, StringComparison.Ordinal)
                    || string.Equals(rawKey, seriesKey, StringComparison.Ordinal))
                {
                    return [];
                }

                if (rawKey.Length >= 8
                    && (titleKey.StartsWith(rawKey, StringComparison.Ordinal)
                        || rawKey.StartsWith(titleKey, StringComparison.Ordinal)))
                {
                    return [];
                }
            }
        }

        var parts = nfc.Split(CoAuthorSeparators, StringSplitOptions.RemoveEmptyEntries);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<string>();

        foreach (var part in parts)
        {
            var cleaned = NormalizeFullwidthAscii(part).Trim();
            var stripped = TrailingParensRegex().Replace(cleaned, string.Empty).Trim();
            if (stripped.Length > 0)
            {
                cleaned = stripped;
            }

            cleaned = CollapseSpaces(cleaned);
            if (cleaned.Length == 0 || cleaned.Length > 28 || IsInvalidAuthorToken(cleaned))
            {
                continue;
            }

            var key = AuthorGroupingKey(cleaned);
            if (key.Length > 0 && seen.Add(key))
            {
                results.Add(cleaned);
            }
        }

        return results;
    }
}

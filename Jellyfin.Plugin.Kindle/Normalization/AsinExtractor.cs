using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Kindle.Normalization;

/// <summary>
/// Extracts Amazon/Kindle ASINs and ISBN-10/ISBN-13 identifiers from paths, filenames, and OPF strings.
/// </summary>
public static partial class AsinExtractor
{
    [GeneratedRegex(@"(?<![A-Z0-9])(B0[A-Z0-9]{8})(?![A-Z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex AsinRegex();

    [GeneratedRegex(@"(?<![0-9])(97[89][-\s]?(?:[0-9][-\s]?){9}[0-9])(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Isbn13Regex();

    [GeneratedRegex(@"(?<![0-9A-Z])([0-9][-\s]?(?:[0-9][-\s]?){8}[0-9X])(?![0-9A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex Isbn10Regex();

    /// <summary>
    /// Extracts a 10-character Kindle ASIN (starting with <c>B0</c>) from any input text or file path.
    /// </summary>
    /// <param name="input">Path, filename, or identifier text.</param>
    /// <returns>The uppercase ASIN, or <c>null</c> if none is found.</returns>
    public static string? ExtractAsin(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var match = AsinRegex().Match(input.ToUpperInvariant());
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// Extracts a normalized digits-only ISBN-13 (preferred) or ISBN-10 from any text.
    /// </summary>
    /// <param name="input">Identifier text or path.</param>
    /// <returns>The normalized ISBN, or <c>null</c> if none is found.</returns>
    public static string? ExtractIsbn(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var upper = input.ToUpperInvariant();
        var match13 = Isbn13Regex().Match(upper);
        if (match13.Success)
        {
            var digits = StripHyphensAndSpaces(match13.Groups[1].Value);
            if (IsValidIsbn13(digits))
            {
                return digits;
            }
        }

        var match10 = Isbn10Regex().Match(upper);
        if (match10.Success)
        {
            var digits = StripHyphensAndSpaces(match10.Groups[1].Value);
            if (IsValidIsbn10(digits))
            {
                return digits;
            }
        }

        return null;
    }

    /// <summary>
    /// Extracts the first ASIN found across a sequence of candidate strings.
    /// </summary>
    /// <param name="candidates">Candidate strings in priority order.</param>
    /// <returns>The first valid ASIN, or <c>null</c>.</returns>
    public static string? FirstAsin(IEnumerable<string?> candidates)
    {
        foreach (var candidate in candidates)
        {
            var asin = ExtractAsin(candidate);
            if (asin is not null)
            {
                return asin;
            }
        }

        return null;
    }

    /// <summary>
    /// Extracts the first ISBN found across a sequence of candidate strings.
    /// </summary>
    /// <param name="candidates">Candidate strings in priority order.</param>
    /// <returns>The first valid ISBN, or <c>null</c>.</returns>
    public static string? FirstIsbn(IEnumerable<string?> candidates)
    {
        foreach (var candidate in candidates)
        {
            var isbn = ExtractIsbn(candidate);
            if (isbn is not null)
            {
                return isbn;
            }
        }

        return null;
    }

    private static string StripHyphensAndSpaces(string raw)
    {
        return raw.Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);
    }

    private static bool IsValidIsbn13(string digits)
    {
        if (digits.Length != 13)
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < 13; i++)
        {
            if (digits[i] < '0' || digits[i] > '9')
            {
                return false;
            }

            var digit = digits[i] - '0';
            sum += (i % 2 == 0) ? digit : digit * 3;
        }

        return sum % 10 == 0;
    }

    private static bool IsValidIsbn10(string digits)
    {
        if (digits.Length != 10)
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < 10; i++)
        {
            int val;
            if (i == 9 && digits[i] == 'X')
            {
                val = 10;
            }
            else if (digits[i] >= '0' && digits[i] <= '9')
            {
                val = digits[i] - '0';
            }
            else
            {
                return false;
            }

            sum += val * (10 - i);
        }

        return sum % 11 == 0;
    }
}

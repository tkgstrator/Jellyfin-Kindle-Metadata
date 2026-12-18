using Jellyfin.Plugin.Kindle.Normalization;
using Xunit;

namespace Jellyfin.Plugin.Kindle.Tests;

public class AsinExtractorTests
{
    [Fact]
    public void ExtractAsinFindsKindleAsinInPathsAndIdentifiers()
    {
        Assert.Equal("B0C42LDDR3", AsinExtractor.ExtractAsin("/books/manga/B0C42LDDR3/book.epub"));
        Assert.Equal("B08F1R4VWJ", AsinExtractor.ExtractAsin("urn:asin:b08f1r4vwj"));
        Assert.Null(AsinExtractor.ExtractAsin("/books/manga/normal_title.epub"));
    }

    [Fact]
    public void ExtractIsbnValidatesCheckDigitsForIsbn13AndIsbn10()
    {
        Assert.Equal("9784832246355", AsinExtractor.ExtractIsbn("urn:isbn:978-4-8322-4635-5"));
        Assert.Equal("4832246356", AsinExtractor.ExtractIsbn("ISBN 4-8322-4635-6"));
        Assert.Null(AsinExtractor.ExtractIsbn("9784832246350"));
    }
}

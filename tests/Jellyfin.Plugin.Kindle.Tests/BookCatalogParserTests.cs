using Jellyfin.Plugin.Kindle.Catalog;
using Jellyfin.Plugin.Kindle.Configuration;
using Xunit;

namespace Jellyfin.Plugin.Kindle.Tests;

public class BookCatalogParserTests
{
    [Fact]
    public void BuildsAmazonAsinCoverUrlPerStorefront()
    {
        Assert.Equal(
            "https://images-na.ssl-images-amazon.com/images/P/B0C42LDDR3.09.LZZZZZZZ.jpg",
            BookCatalog.BuildAmazonAsinCoverUrl("b0c42lddr3", KindleStorefront.Japan));
        Assert.Equal(
            "https://images-na.ssl-images-amazon.com/images/P/B0C42LDDR3.01.LZZZZZZZ.jpg",
            BookCatalog.BuildAmazonAsinCoverUrl("B0C42LDDR3", KindleStorefront.UnitedStates));
    }

    [Fact]
    public void ParsesOpenBdResponseWithCollationKey()
    {
        const string json = """
        [
          {
            "onix": {
              "DescriptiveDetail": {
                "TitleDetail": {
                  "TitleElement": {
                    "TitleText": {
                      "collationkey": "ユルキャン △",
                      "content": "ゆるキャン△ 1"
                    }
                  }
                }
              },
              "CollateralDetail": {
                "TextContent": [
                  { "Text": "冬キャンを楽しむ女子高生たち。" }
                ]
              }
            },
            "summary": {
              "isbn": "9784832246355",
              "title": "ゆるキャン△ 1",
              "series": "まんがタイムKRコミックス",
              "publisher": "芳文社",
              "pubdate": "20151112",
              "cover": "https://cover.openbd.jp/9784832246355.jpg",
              "author": "あfろ"
            }
          }
        ]
        """;

        var entry = BookCatalog.ParseOpenBdResponse(json);
        Assert.NotNull(entry);
        Assert.Equal("OpenBD", entry.Source);
        Assert.Equal("ゆるキャン△ 1", entry.Title);
        Assert.Equal("ユルキャン △", entry.SortTitle);
        Assert.Equal(["あfろ"], entry.Authors);
        Assert.Equal("芳文社", entry.Publisher);
        Assert.Equal(2015, entry.PublishedDate?.Year);
        Assert.Equal("https://cover.openbd.jp/9784832246355.jpg", entry.CoverUrl);
    }

    [Fact]
    public void ParsesGoogleBooksAndNdlAndRakutenResponses()
    {
        const string googleJson = """
        {
          "items": [
            {
              "volumeInfo": {
                "title": "電波女と青春男",
                "authors": ["入間 人間"],
                "publisher": "アスキー・メディアワークス",
                "publishedDate": "2009-01-10",
                "categories": ["Light Novel"],
                "industryIdentifiers": [{ "type": "ISBN_13", "identifier": "9784048674683" }],
                "imageLinks": { "thumbnail": "http://books.google.com/thumb.jpg" }
              }
            }
          ]
        }
        """;

        var google = BookCatalog.ParseGoogleBooksResponse(googleJson);
        Assert.Single(google);
        Assert.Equal("電波女と青春男", google[0].Title);
        Assert.Equal(["入間 人間"], google[0].Authors);
        Assert.Equal("https://books.google.com/thumb.jpg", google[0].CoverUrl);
        Assert.Equal("9784048674683", google[0].Isbn);

        const string ndlXml = """
        <?xml version="1.0" encoding="UTF-8"?>
        <rss version="2.0" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/">
          <channel>
            <item>
              <title>FX戦士くるみちゃん 1</title>
              <dc:creator>炭酸だいすき</dc:creator>
              <dc:publisher>KADOKAWA</dc:publisher>
              <dcterms:issued>2021</dcterms:issued>
              <dc:identifier>9784046806666</dc:identifier>
            </item>
          </channel>
        </rss>
        """;

        var ndl = BookCatalog.ParseNdlOpenSearchResponse(ndlXml);
        Assert.Single(ndl);
        Assert.Equal("FX戦士くるみちゃん 1", ndl[0].Title);
        Assert.Equal(["炭酸だいすき"], ndl[0].Authors);
        Assert.Equal(2021, ndl[0].PublishedDate?.Year);

        const string rakutenJson = """
        {
          "Items": [
            {
              "Item": {
                "title": "FX戦士くるみちゃん 1",
                "titleKana": "エフエックスセンシクルミチャン",
                "author": "炭酸だいすき",
                "publisherName": "KADOKAWA",
                "seriesName": "MFコミックス フラッパーシリーズ",
                "salesDate": "2021年07月21日",
                "isbn": "9784046806666",
                "largeImageUrl": "https://thumbnail.image.rakuten.co.jp/sample.jpg?_ex=200x200"
              }
            }
          ]
        }
        """;

        var rakuten = BookCatalog.ParseRakutenBooksResponse(rakutenJson);
        Assert.Single(rakuten);
        Assert.Equal("エフエックスセンシクルミチャン", rakuten[0].SortTitle);
        Assert.Equal("https://thumbnail.image.rakuten.co.jp/sample.jpg", rakuten[0].CoverUrl);
        Assert.Equal(2021, rakuten[0].PublishedDate?.Year);
    }
}

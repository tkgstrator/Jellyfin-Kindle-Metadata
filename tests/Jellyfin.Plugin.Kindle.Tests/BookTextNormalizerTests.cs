using Jellyfin.Plugin.Kindle.Normalization;
using Xunit;

namespace Jellyfin.Plugin.Kindle.Tests;

public class BookTextNormalizerTests
{
    [Fact]
    public void AuthorGroupingKeyNormalizesSpacesFullwidthAndNfd()
    {
        Assert.Equal(
            BookTextNormalizer.AuthorGroupingKey("土橋 真二郎"),
            BookTextNormalizer.AuthorGroupingKey("土橋真二郎"));
        Assert.Equal(
            BookTextNormalizer.AuthorGroupingKey("て\u3099らうえあ"),
            BookTextNormalizer.AuthorGroupingKey("でらうえあ"));
        Assert.Equal(
            BookTextNormalizer.AuthorGroupingKey("あｆろ"),
            BookTextNormalizer.AuthorGroupingKey("あfろ"));
    }

    [Fact]
    public void ParseAuthorsSplitsCoAuthorsAndPreservesKatakanaAndMiddleDots()
    {
        Assert.Equal(
            ["倉田英之", "スタジオオルフェ"],
            BookTextNormalizer.ParseAuthors("倉田英之, スタジオオルフェ"));
        Assert.Equal(
            ["きづきあきら", "サトウナンキ"],
            BookTextNormalizer.ParseAuthors("きづきあきら＋サトウナンキ"));
        Assert.Equal(
            ["ヒロ 前田", "テッド 寺倉", "ロス・タロック"],
            BookTextNormalizer.ParseAuthors("ヒロ 前田, テッド 寺倉, ロス・タロック"));
        Assert.Equal(
            ["G・K・チェスタトン"],
            BookTextNormalizer.ParseAuthors("Ｇ・Ｋ・チェスタトン"));
        Assert.Equal(
            ["三秋縋"],
            BookTextNormalizer.ParseAuthors("三秋縋（メディアワークス文庫「三日間の幸福」）"));
    }

    [Fact]
    public void ParseAuthorsRejectsTitlesMagazinesAndAsins()
    {
        Assert.Empty(BookTextNormalizer.ParseAuthors("COMIC BAVEL (コミックバベル) 2022年1月号【Kindle Special Version】 [雑誌]"));
        Assert.Empty(BookTextNormalizer.ParseAuthors("かくれんぼ", "かくれんぼ"));
        Assert.Empty(BookTextNormalizer.ParseAuthors("B0C42LDDR3"));
        Assert.Empty(BookTextNormalizer.ParseAuthors("_kfx"));
    }

    [Fact]
    public void InferSeriesNameAndVolumeNumberHandleJapaneseAndEnglishPatterns()
    {
        Assert.Equal("女の解体新書", BookTextNormalizer.InferSeriesName("女の解体新書 2"));
        Assert.Equal(2, BookTextNormalizer.InferVolumeNumber("女の解体新書 2"));

        Assert.Equal("中学性日記", BookTextNormalizer.InferSeriesName("中学性日記 ： 4"));
        Assert.Equal(4, BookTextNormalizer.InferVolumeNumber("中学性日記 ： 4"));

        Assert.Equal("優し異世界へようこそ", BookTextNormalizer.InferSeriesName("2集 優し異世界へようこそ"));
        Assert.Equal(2, BookTextNormalizer.InferVolumeNumber("2集 優し異世界へようこそ"));

        Assert.Equal("FX戦士くるみちゃん 1", BookTextNormalizer.StripPublisherSuffixes("FX戦士くるみちゃん　1 (MFコミックス)"));
        Assert.Equal("FX戦士くるみちゃん", BookTextNormalizer.InferSeriesName("FX戦士くるみちゃん　1 (MFコミックス)"));
        Assert.Equal("MFコミックス", BookTextNormalizer.ExtractImprint("FX戦士くるみちゃん　1 (MFコミックス)"));

        Assert.Equal("あいうら", BookTextNormalizer.InferSeriesName("あいうら(6) (角川コミックス・エース・エクストラ)"));
        Assert.Equal(6, BookTextNormalizer.InferVolumeNumber("あいうら(6) (角川コミックス・エース・エクストラ)"));
    }
}

using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Jellyfin.Plugin.Kindle.Configuration;
using Jellyfin.Plugin.Kindle.ExternalIds;
using Jellyfin.Plugin.Kindle.Local;
using Jellyfin.Plugin.Kindle.Providers;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.Kindle.Tests;

public class EpubMetadataReaderTests
{
    [Fact]
    public void ReadsEmbeddedOpfAndCoverImageFromEpubArchive()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"kindle-test-{Guid.NewGuid():N}.epub");
        try
        {
            var fakeJpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46 };
            CreateSampleEpub(tempPath, fakeJpeg);

            var reader = new EpubMetadataReader();
            var meta = reader.ReadFromBookPath(tempPath);
            Assert.NotNull(meta);
            Assert.Equal("ゆるキャン△　１巻 (まんがタイムKRコミックス)", meta.Title);
            Assert.Equal(["あｆろ"], meta.Authors);
            Assert.Equal("芳文社", meta.Publisher);
            Assert.Equal("B017I29M34", meta.Asin);
            Assert.Equal("9784832246355", meta.Isbn);
            Assert.Equal("ゆるキャン△", meta.SeriesName);
            Assert.Equal(1, meta.VolumeIndex);
            Assert.Equal("OEBPS/images/cover.jpg", meta.CoverEntryPath);

            var cover = reader.ExtractCoverImage(tempPath);
            Assert.NotNull(cover);
            Assert.Equal(".jpg", cover.Value.Extension);
            Assert.Equal(fakeJpeg, cover.Value.Data);

            var book = KindleLocalBookProvider.BuildBook(
                meta.Title!,
                meta,
                tempPath,
                new PluginConfiguration(),
                out var authors);

            Assert.Equal("ゆるキャン△ １巻", book.Name);
            Assert.Equal("ゆるキャン△", book.SeriesName);
            Assert.Equal(1, book.IndexNumber);
            Assert.Equal(["あfろ"], authors);
            Assert.Equal("B017I29M34", book.GetProviderId(ProviderKeys.KindleAsin));
            Assert.Equal("9784832246355", book.GetProviderId(ProviderKeys.Isbn));
            Assert.Contains("まんがタイムKRコミックス", book.Genres);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private static void CreateSampleEpub(string path, byte[] coverBytes)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);

        WriteTextEntry(
            archive,
            "META-INF/container.xml",
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles>
                <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/>
              </rootfiles>
            </container>
            """);

        WriteTextEntry(
            archive,
            "OEBPS/content.opf",
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:title>ゆるキャン△　１巻 (まんがタイムKRコミックス)</dc:title>
                <dc:creator>あｆろ</dc:creator>
                <dc:publisher>芳文社</dc:publisher>
                <dc:date>2015-11-12</dc:date>
                <dc:description>&lt;p&gt;富士山のふもとでキャンプ。&lt;/p&gt;</dc:description>
                <dc:identifier>urn:asin:B017I29M34</dc:identifier>
                <dc:identifier>urn:isbn:978-4-8322-4635-5</dc:identifier>
                <meta name="calibre:series" content="ゆるキャン△" />
                <meta name="calibre:series_index" content="1.0" />
              </metadata>
              <manifest>
                <item id="cover-img" href="images/cover.jpg" media-type="image/jpeg" properties="cover-image" />
              </manifest>
            </package>
            """);

        var coverEntry = archive.CreateEntry("OEBPS/images/cover.jpg");
        using var stream = coverEntry.Open();
        stream.Write(coverBytes, 0, coverBytes.Length);
    }

    private static void WriteTextEntry(ZipArchive archive, string entryPath, string content)
    {
        var entry = archive.CreateEntry(entryPath);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content);
    }
}

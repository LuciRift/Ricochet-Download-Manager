using System.Net.Http.Headers;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Tests;

public sealed class MiscTests
{
    [Theory]
    [InlineData("movie.MKV", Categories.Video)]
    [InlineData("setup.exe", Categories.Programs)]
    [InlineData("archive.tar.gz", Categories.Archives)]
    [InlineData("noext", Categories.Other)]
    public void Categories_follow_the_extension(string name, string expected) =>
        Assert.Equal(expected, Categories.For(name, DownloadKind.Http));

    [Fact]
    public void Content_disposition_star_wins_and_is_cleaned()
    {
        var header = ContentDispositionHeaderValue.Parse("attachment; filename=\"a.txt\"; filename*=UTF-8''r%C3%A9sum%C3%A9%3F.pdf");
        Assert.Equal("résumé_.pdf", FileNames.FromContentDisposition(header));
    }

    [Fact]
    public void Sizes_read_naturally()
    {
        Assert.Equal("512 B", Sizes.Bytes(512));
        Assert.Equal("1.50 KB", Sizes.Bytes(1536));
        Assert.Equal("9.80 GB", Sizes.Bytes(9.8 * 1024 * 1024 * 1024));
        Assert.Equal("98.0 GB", Sizes.Bytes(98.0 * 1024 * 1024 * 1024));
        Assert.Equal("6m 05s", Sizes.Eta(TimeSpan.FromSeconds(365)));
    }

    [Fact]
    public void Unique_names_avoid_existing_files()
    {
        var folder = Directory.CreateTempSubdirectory("ricochet-names").FullName;
        File.WriteAllText(Path.Combine(folder, "a.zip"), "x");
        File.WriteAllText(Path.Combine(folder, "a (1).zip.ricochet"), "x");
        Assert.Equal("a (2).zip", FileNames.Unique(folder, "a.zip"));
        Directory.Delete(folder, true);
    }

    [Fact]
    public async Task Throttle_without_a_rate_never_waits()
    {
        var throttle = new Throttle();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++) await throttle.SpendAsync(1 << 20, CancellationToken.None);
        Assert.True(clock.ElapsedMilliseconds < 200);
    }
}

public sealed class RoutingTests
{
    [Theory]
    [InlineData("https://archive.org/download/x/x_archive.torrent", DownloadKind.Torrent)]
    [InlineData("magnet:?xt=urn:btih:08ada5a7a6183aae1e09d831df6748d566095a10", DownloadKind.Torrent)]
    [InlineData("https://www.youtube.com/watch?v=aqz-KE-bpKQ", DownloadKind.Video)]
    [InlineData("https://archive.org/details/BigBuckBunny_124", DownloadKind.Video)]
    [InlineData("https://example.com/file.zip", DownloadKind.Http)]
    [InlineData("ftp://ftp.example.com/a.iso", DownloadKind.Ftp)]
    [InlineData("sftp://me@host/a.iso", DownloadKind.Sftp)]
    public async Task Links_go_to_the_right_engine(string link, DownloadKind expected)
    {
        Ricochet.Core.Infrastructure.Log.WriteToDisk = false;
        var store = Path.Combine(Path.GetTempPath(), "ricochet-tests", Guid.NewGuid().ToString("N"), "d.json");
        await using var manager = DownloadManager.CreateDefault(new Settings(), new Ricochet.Core.Engines.ToolManager(), store);
        Assert.Equal(expected, manager.EngineFor(link)?.Kind);
    }
}

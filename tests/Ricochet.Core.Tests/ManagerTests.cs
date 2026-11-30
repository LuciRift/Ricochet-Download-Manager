using System.Security.Cryptography;
using Ricochet.Core.Engines;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Tests;

[Collection("engine")]
public sealed class ManagerTests : IAsyncLifetime
{
    private TestServer _server = null!;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ricochet-tests", Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        Log.WriteToDisk = false;
        HttpEngine.MinimumSegment = 256 * 1024;
        _server = await TestServer.StartAsync(2 * 1024 * 1024);
        Directory.CreateDirectory(_root);
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private Settings NewSettings() => new() { DownloadFolder = Path.Combine(_root, "out"), SortIntoCategories = true };

    [Fact]
    public async Task Added_link_downloads_into_its_category_and_is_saved()
    {
        var store = Path.Combine(_root, "downloads.json");
        var done = new TaskCompletionSource<DownloadItem>();
        await using (var manager = new DownloadManager(NewSettings(), store))
        {
            manager.Completed += item => done.TrySetResult(item);
            manager.Failed += item => done.TrySetException(new Exception(item.Error));
            var probe = await manager.ProbeAsync(_server.BaseUrl + "/named");
            manager.Add(new AddRequest { Source = probe.Source, Probe = probe });

            var item = await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(DownloadState.Completed, item.State);
            Assert.Equal(Categories.Documents, item.Category);
            Assert.EndsWith(Path.Combine("out", "Documents", "report 2026.pdf"), item.FullPath);
            Assert.Equal(_server.Hash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(item.FullPath))));
        }

        await using var reopened = new DownloadManager(NewSettings(), store);
        var saved = Assert.Single(reopened.Items);
        Assert.Equal(DownloadState.Completed, saved.State);
        Assert.Equal("report 2026.pdf", saved.FileName);
    }

    [Fact]
    public async Task Same_name_twice_gets_a_second_name()
    {
        await using var manager = new DownloadManager(NewSettings(), Path.Combine(_root, "d.json"));
        var probe = await manager.ProbeAsync(_server.BaseUrl + "/ranged/file.bin");
        var first = manager.Add(new AddRequest { Source = probe.Source, Probe = probe, StartNow = false });
        var second = manager.Add(new AddRequest { Source = probe.Source, Probe = probe, StartNow = false });
        Assert.Equal("file.bin", first.FileName);
        Assert.Equal("file (1).bin", second.FileName);
        Assert.Equal(DownloadState.Paused, second.State);
    }

    [Fact]
    public async Task Concurrency_limit_queues_the_rest()
    {
        var settings = NewSettings();
        settings.MaxConcurrent = 1;
        await using var manager = new DownloadManager(settings, Path.Combine(_root, "c.json"));
        var probe = await manager.ProbeAsync(_server.BaseUrl + "/slow/file.bin");
        var a = manager.Add(new AddRequest { Source = probe.Source, Probe = probe });
        var b = manager.Add(new AddRequest { Source = probe.Source, Probe = probe });
        await Task.Delay(300);
        Assert.True(a.IsActive);
        Assert.Equal(DownloadState.Queued, b.State);
        manager.PauseAll();
    }

    [Fact]
    public async Task Interrupted_downloads_come_back_queued()
    {
        var store = Path.Combine(_root, "i.json");
        JsonStore.Save(store, new List<DownloadItem>
        {
            new() { Source = "https://example.com/a.zip", FileName = "a.zip", State = DownloadState.Downloading },
            new() { Source = "https://example.com/b.zip", FileName = "b.zip", State = DownloadState.Paused },
        });
        var settings = NewSettings();
        settings.Schedule = new ScheduleSettings { Enabled = true, Days = [], Start = TimeSpan.Zero, Stop = TimeSpan.FromHours(1) };
        var manager = new DownloadManager(settings, store);
        Assert.Equal(DownloadState.Queued, manager.Items[0].State);
        Assert.Equal(DownloadState.Paused, manager.Items[1].State);
        await manager.DisposeAsync();
    }

    [Fact]
    public async Task Ftp_password_is_sealed_and_removed_from_the_link()
    {
        var engines = new IDownloadEngine[] { new FtpEngine() };
        var manager = new DownloadManager(NewSettings(), Path.Combine(_root, "f.json"), engines);
        var item = manager.Add(new AddRequest { Source = "ftp://alice:s3cret@ftp.example.com/pub/file.iso", StartNow = false });
        Assert.DoesNotContain("s3cret", item.Source);
        Assert.Equal("s3cret", Secrets.Open(item.SealedSecret));
        Assert.Equal("file.iso", item.FileName);
        await manager.DisposeAsync();
    }
}

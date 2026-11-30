using System.Diagnostics;
using System.Security.Cryptography;
using Ricochet.Core.Engines;
using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Tests;

[Collection("engine")]
public sealed class HttpEngineTests : IAsyncLifetime
{
    private TestServer _server = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ricochet-tests", Guid.NewGuid().ToString("N"));
    private readonly HttpClientFactory _clients = new();

    public async Task InitializeAsync()
    {
        Log.WriteToDisk = false;
        HttpEngine.MinimumSegment = 256 * 1024;
        _server = await TestServer.StartAsync();
        Directory.CreateDirectory(_folder);
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _clients.Dispose();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private DownloadJob Job(string path, params Throttle[] throttles) => new()
    {
        Item = new DownloadItem { Source = _server.BaseUrl + path, Folder = _folder, FileName = "file.bin", Kind = DownloadKind.Http },
        Settings = new Settings { ConnectionsPerFile = 8, Retries = 2 },
        Throttles = throttles.Length > 0 ? throttles : [new Throttle()],
    };

    private string HashOf(DownloadItem item) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(item.FullPath)));

    [Fact]
    public async Task Probe_reads_size_ranges_and_name()
    {
        var engine = new HttpEngine(_clients);
        var probe = await engine.ProbeAsync(_server.BaseUrl + "/named", CancellationToken.None);
        Assert.True(probe.Ok, probe.Error);
        Assert.Equal(_server.Payload.Length, probe.TotalBytes);
        Assert.True(probe.Resumable);
        Assert.Equal("report 2026.pdf", probe.FileName);
    }

    [Fact]
    public async Task Segmented_download_matches_the_source()
    {
        var job = Job("/ranged/file.bin");
        await new HttpEngine(_clients).RunAsync(job, CancellationToken.None);
        Assert.Equal(_server.Hash, HashOf(job.Item));
        Assert.Equal(_server.Payload.Length, job.Item.DoneBytes);
        Assert.False(File.Exists(job.Item.PartPath));
    }

    [Fact]
    public void Plan_splits_into_connections_and_covers_every_byte()
    {
        var plan = HttpEngine.Plan(10_000_000, resumable: true, connections: 8);
        Assert.Equal(8, plan.Count);
        Assert.Equal(0, plan[0].Start);
        Assert.Equal(9_999_999, plan[^1].End);
        for (var i = 1; i < plan.Count; i++) Assert.Equal(plan[i - 1].End + 1, plan[i].Start);
        Assert.Single(HttpEngine.Plan(10_000_000, resumable: false, connections: 8));
    }

    [Fact]
    public async Task Paused_download_resumes_without_starting_over()
    {
        var job = Job("/slow/file.bin");
        var engine = new HttpEngine(_clients);
        using (var pause = new CancellationTokenSource(TimeSpan.FromSeconds(1.5)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.RunAsync(job, pause.Token));
        }
        var before = job.Item.DoneBytes;
        Assert.True(before > 0, "Nothing was downloaded before the pause.");
        Assert.True(File.Exists(job.Item.PartPath));
        Assert.NotEmpty(job.Item.Segments);
        Assert.Equal(before, job.Item.Segments.Sum(s => s.Done));
        var resumeFrom = job.Item.Segments.Where(s => !s.IsFinished).Select(s => s.Position).ToHashSet();
        _server.RangeStarts.Clear();

        await engine.RunAsync(job, CancellationToken.None);
        Assert.Equal(_server.Hash, HashOf(job.Item));
        // Every unfinished range carried on from exactly where it stopped,
        // and nothing asked for the start of the file again.
        var starts = _server.RangeStarts.ToHashSet();
        Assert.Subset(starts, resumeFrom);
        if (!resumeFrom.Contains(0)) Assert.DoesNotContain(0L, starts);
    }

    [Fact]
    public async Task Server_that_limits_connections_is_met_with_fewer()
    {
        var job = Job("/limited/file.bin");
        await new HttpEngine(_clients).RunAsync(job, CancellationToken.None);
        Assert.Equal(_server.Hash, HashOf(job.Item));
    }

    [Fact]
    public async Task Server_without_ranges_gets_one_connection()
    {
        var job = Job("/plain/file.bin");
        await new HttpEngine(_clients).RunAsync(job, CancellationToken.None);
        Assert.False(job.Item.Resumable);
        Assert.Equal(_server.Hash, HashOf(job.Item));
    }

    [Fact]
    public async Task Unknown_length_downloads_to_the_end_of_the_stream()
    {
        var job = Job("/chunked/file.bin");
        await new HttpEngine(_clients).RunAsync(job, CancellationToken.None);
        Assert.Equal(_server.Payload.Length, job.Item.TotalBytes);
        Assert.Equal(_server.Hash, HashOf(job.Item));
    }

    [Fact]
    public async Task Speed_cap_is_honoured()
    {
        const long cap = 2 * 1024 * 1024;
        var job = Job("/ranged/file.bin", new Throttle(cap));
        var clock = Stopwatch.StartNew();
        await new HttpEngine(_clients).RunAsync(job, CancellationToken.None);
        var expected = _server.Payload.Length / (double)cap;
        // A quarter second of burst is allowed, so the floor is that much early.
        Assert.InRange(clock.Elapsed.TotalSeconds, expected * 0.9 - 0.25, expected * 1.6);
        Assert.Equal(_server.Hash, HashOf(job.Item));
    }

    [Fact]
    public async Task Missing_file_fails_with_the_status()
    {
        var job = Job("/nothing-here");
        var error = await Assert.ThrowsAsync<DownloadException>(() => new HttpEngine(_clients).RunAsync(job, CancellationToken.None));
        Assert.Contains("404", error.Message);
    }
}

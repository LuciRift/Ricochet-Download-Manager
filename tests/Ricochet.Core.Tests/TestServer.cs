using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ricochet.Core.Tests;

/// <summary>
/// A Kestrel server on a free local port with one payload served four ways:
/// with ranges, without ranges, without a length, and slowly.
/// </summary>
public sealed class TestServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private long _served;

    public byte[] Payload { get; }
    public string Hash { get; }
    public string BaseUrl { get; }
    public long BytesServed => Interlocked.Read(ref _served);
    /// <summary>Where each ranged request asked to start.</summary>
    public System.Collections.Concurrent.ConcurrentBag<long> RangeStarts { get; } = [];

    private TestServer(WebApplication app, byte[] payload, string baseUrl)
    {
        _app = app;
        Payload = payload;
        Hash = Convert.ToHexString(SHA256.HashData(payload));
        BaseUrl = baseUrl;
    }

    public static async Task<TestServer> StartAsync(int size = 8 * 1024 * 1024)
    {
        var payload = new byte[size];
        new Random(42).NextBytes(payload);

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        TestServer? server = null;

        app.MapGet("/ranged/file.bin", (HttpContext context) => Serve(context, server!, ranges: true, length: true, slow: false));
        app.MapGet("/plain/file.bin", (HttpContext context) => Serve(context, server!, ranges: false, length: true, slow: false));
        app.MapGet("/chunked/file.bin", (HttpContext context) => Serve(context, server!, ranges: false, length: false, slow: false));
        app.MapGet("/slow/file.bin", (HttpContext context) => Serve(context, server!, ranges: true, length: true, slow: true));
        var open = 0;
        app.MapGet("/limited/file.bin", async (HttpContext context) =>
        {
            if (Interlocked.Increment(ref open) > 2)
            {
                Interlocked.Decrement(ref open);
                context.Response.StatusCode = 429;
                return;
            }
            try { await Serve(context, server!, ranges: true, length: true, slow: true); }
            finally { Interlocked.Decrement(ref open); }
        });
        app.MapGet("/named", (HttpContext context) =>
        {
            context.Response.Headers.ContentDisposition = "attachment; filename=\"report 2026.pdf\"";
            return Serve(context, server!, ranges: true, length: true, slow: false);
        });

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        server = new TestServer(app, payload, address);
        return server;
    }

    private static async Task Serve(HttpContext context, TestServer server, bool ranges, bool length, bool slow)
    {
        var data = server.Payload;
        long start = 0, end = data.Length - 1;
        var range = context.Request.Headers.Range.ToString();
        if (ranges && range.StartsWith("bytes=", StringComparison.Ordinal))
        {
            var parts = range[6..].Split('-');
            start = long.Parse(parts[0]);
            server.RangeStarts.Add(start);
            if (parts[1].Length > 0) end = Math.Min(long.Parse(parts[1]), data.Length - 1);
            context.Response.StatusCode = 206;
            context.Response.Headers.ContentRange = $"bytes {start}-{end}/{data.Length}";
        }
        if (ranges) context.Response.Headers.AcceptRanges = "bytes";
        var count = end - start + 1;
        if (length) context.Response.ContentLength = count;
        context.Response.ContentType = "application/octet-stream";

        var offset = start;
        while (offset <= end)
        {
            var chunk = (int)Math.Min(slow ? 8 * 1024 : 64 * 1024, end - offset + 1);
            try
            {
                await context.Response.Body.WriteAsync(data.AsMemory((int)offset, chunk), context.RequestAborted);
            }
            catch (Exception) when (context.RequestAborted.IsCancellationRequested)
            {
                return;
            }
            Interlocked.Add(ref server._served, chunk);
            offset += chunk;
            if (slow) await Task.Delay(25, context.RequestAborted).ContinueWith(_ => { });
            if (context.RequestAborted.IsCancellationRequested) return;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

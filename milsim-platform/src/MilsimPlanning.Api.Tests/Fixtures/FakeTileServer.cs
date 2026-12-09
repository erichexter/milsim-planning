using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;

namespace MilsimPlanning.Api.Tests.Fixtures;

/// <summary>
/// A tile server for the tile test (MP1, #1027), plugged in under the real <c>HttpTileFetcher</c> as its
/// HTTP handler, so tests never reach the internet. It answers every <c>.../{z}/{a}/{b}</c> path with a
/// small PNG unless told to fail a zoom, to answer with a web page, or to be down.
/// </summary>
public sealed class FakeTileServer : HttpMessageHandler
{
    public ConcurrentQueue<Uri> Requests { get; } = new();

    /// <summary>Zooms that answer 404, like a layer with no tiles that deep.</summary>
    public HashSet<int> Missing { get; } = [];

    /// <summary>The content type of a good answer. A captive portal answers text/html.</summary>
    public string ContentType { get; set; } = "image/png";

    /// <summary>
    /// The bytes of a good answer. The tile test only reads the status and type, so four bytes do;
    /// the link preview (#1149) decodes the tile, so its tests put a real PNG here.
    /// </summary>
    public byte[] Body { get; set; } = [0x89, 0x50, 0x4E, 0x47];

    /// <summary>The server does not answer at all.</summary>
    public bool Down { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Uri uri = request.RequestUri!;
        Requests.Enqueue(uri);
        if (Down) throw new HttpRequestException("Connection refused");
        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int z = int.Parse(segments[^3]);
        if (Missing.Contains(z)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        var content = new ByteArrayContent(Body);
        content.Headers.ContentType = new MediaTypeHeaderValue(ContentType);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }

    /// <summary>The client factory disposes expired handlers; this one lives as long as the test.</summary>
    protected override void Dispose(bool disposing) { }
}

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Utopic;

byte[] data = "test release"u8.ToArray();
string sha = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
var github = new FakeGitHub();
using var client = new HttpClient(github);

Task<GameUpdate> Check(string tag, string installed = "2.0 RC", string runtime = "win-x64",
    string asset = "Utopic.exe", bool draft = false, bool prerelease = false, string digest = null)
{
    github.Content = JsonContent.Create(new
    {
        tag_name = tag, draft, prerelease,
        assets = new[] { new { id = 42, name = asset, state = "uploaded", size = data.Length, digest = digest ?? "sha256:" + sha } }
    });
    return GameUpdate.CheckAsync(client, installed, runtime, CancellationToken.None);
}

static void Expect(bool success, string test)
{
    if (!success) throw new Exception(test);
}

Expect(await Check("v2.0RC") == null, "same candidate as menu");
Expect(await Check("v2.0.0", "2.0") == null, "equal versions with different precision");
Expect(await Check("v2.0-rc.3", "2.0") == null, "candidate before final");
Expect(await Check("v2.0RC2", "2.0 RC1") != null, "numbered candidate");
Expect(await Check("v2.10", "2.9") != null, "numeric version ordering");
Expect(await Check("v1.9.9") == null, "older version");
Expect(await Check("Release") == null, "legacy tag");
Expect(await Check("v3.0", draft: true) == null, "draft");
Expect(await Check("v3.0", prerelease: true) == null, "prerelease");
Expect(await Check("v3.0", digest: "sha256:123") == null, "invalid hash");
Expect(await Check("v3.0", asset: "Utopic.zip") == null, "archive");
Expect(await Check("v3.0", runtime: "osx-arm64") == null, "incompatible platform");
Expect(await Check("v3.0", runtime: "linux-x64", asset: "Utopic-linux-x64") != null, "matching runtime");

var update = await Check("v2.0");
Expect(update?.DisplayVersion == "2.0", "candidate to final");
github.Content = new ByteArrayContent(data);
using var file = new MemoryStream();
int progress = 0;
await update.DownloadAsync(client, file, p => progress = p, CancellationToken.None);
Expect(progress == 100 && data.AsSpan().SequenceEqual(file.ToArray()), "verified download");

foreach (byte[] bad in new byte[][] { data[..^1], [.. data, 0], new byte[data.Length] })
{
    github.Content = new ByteArrayContent(bad);
    try
    {
        await update.DownloadAsync(client, Stream.Null, _ => { }, CancellationToken.None);
        throw new Exception("Accepted invalid download");
    }
    catch (InvalidDataException) { }
}
Console.WriteLine("Update tests passed.");

sealed class FakeGitHub : HttpMessageHandler
{
    public HttpContent Content { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string endpoint = Content is JsonContent ? "latest" : "assets/42";
        if (request.RequestUri.AbsoluteUri != $"https://api.github.com/repos/Yegiyan/Utopic/releases/{endpoint}" ||
            Content is ByteArrayContent && request.Headers.Accept.ToString() != "application/octet-stream")
            throw new Exception($"Unexpected request {request}");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = Content });
    }
}

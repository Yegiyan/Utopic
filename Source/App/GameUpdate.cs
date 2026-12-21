using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Utopic;

internal sealed record GameUpdate(string DisplayVersion, long AssetId, long Size, string Sha256)
{
    private const string Releases = "https://api.github.com/repos/Yegiyan/Utopic/releases";
    private sealed record Release(string TagName, bool Draft, bool Prerelease, Asset[] Assets);
    private sealed record Asset(long Id, string Name, string State, long Size, string Digest);

    // The menu says "2.0 RC" while the corresponding GitHub tag is "v2.0RC".
    // Compare numeric components first, then numbered candidates, then the final release.
    private static (Version Number, long Candidate)? Parse(string version)
    {
        var match = Regex.Match(version ?? "", @"\Av?([0-9]+\.[0-9]+(?:\.[0-9]+){0,2})(?:[ -]?rc\.?([0-9]*))?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var number)) return null;
        var normalized = new Version(number.Major, number.Minor, Math.Max(0, number.Build), Math.Max(0, number.Revision));
        var rc = match.Groups[2];
        if (!rc.Success) return (normalized, long.MaxValue);
        if (rc.Length == 0) return (normalized, 0);
        return int.TryParse(rc.Value, out int candidate) ? (normalized, candidate) : null;
    }

    public static async Task<GameUpdate> CheckAsync(HttpClient client, string current, string runtime, CancellationToken stop)
    {
        using var response = await client.GetAsync($"{Releases}/latest", stop);
        if (!response.IsSuccessStatusCode) return null;
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var release = await response.Content.ReadFromJsonAsync<Release>(json, stop);
        if (release is not { Draft: false, Prerelease: false, Assets: not null } ||
            Parse(current) is not { } installed || Parse(release.TagName) is not { } latest ||
            latest.CompareTo(installed) <= 0) return null;

        // The original unqualified Utopic.exe is the Windows x64 build.
        string extension = runtime.StartsWith("win-", StringComparison.Ordinal) ? ".exe" : "";
        string fileName = $"Utopic-{runtime}{extension}";
        var asset = release.Assets.FirstOrDefault(a => a?.Name == fileName);
        if (asset == null && runtime == "win-x64")
            asset = release.Assets.FirstOrDefault(a => a?.Name == "Utopic.exe");
        if (asset is not { State: "uploaded", Id: > 0, Size: > 0 and <= 512 * 1024 * 1024, Digest: not null } ||
            !Regex.IsMatch(asset.Digest, @"\Asha256:[0-9a-fA-F]{64}\z")) return null;
        return new GameUpdate(release.TagName.TrimStart('v', 'V').ToUpperInvariant(), asset.Id, asset.Size, asset.Digest[7..]);
    }

    public async Task DownloadAsync(HttpClient client, Stream file, Action<int> progress, CancellationToken stop)
    {
        // Use the repository's asset endpoint, never a URL or local filename from release metadata.
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Releases}/assets/{AssetId}");
        request.Headers.Accept.ParseAdd("application/octet-stream");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop);
        response.EnsureSuccessStatusCode();
        using var input = await response.Content.ReadAsStreamAsync(stop);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, stop)) > 0)
        {
            total += read;
            if (total > Size) throw new InvalidDataException();
            hash.AppendData(buffer, 0, read);
            await file.WriteAsync(buffer.AsMemory(0, read), stop);
            progress((int)(total * 100 / Size));
        }
        if (total != Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }
}

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace Utopic;

// One mapping per host session. Only the game thread opens and closes sessions.
internal sealed class InternetHosting : IDisposable
{
    private const int LeaseSeconds = 600;
    private readonly CancellationTokenSource lifetime = new();
    private readonly string tag = $"Utopic-{Guid.NewGuid():N}"[..15];
    internal sealed record State(string Message, string Address = null, bool Checking = false);
    private volatile State current = new("CHECKING ROUTER...", Checking: true);
    public State Current => current;

    // Reopening a lobby must not reuse a mapping the previous lobby is still deleting.
    public static Task Stopped { get; private set; } = Task.CompletedTask;

    public InternetHosting(IPAddress local, IPAddress gateway, int port,
        Func<CancellationToken, Task<UpnpGateway>> discover = null)
    {
        var previous = Stopped;
        Stopped = Task.Run(async () =>
        {
            await previous;
            if (lifetime.IsCancellationRequested) return;
            if (PublicIPv4(local))
                current = new("PUBLIC ADDRESS", $"{local}:{port}");
            else if (gateway == null)
                current = new("NO IPV4 ROUTER - LAN ONLY");
            else
                await RunAsync(local, port, discover ?? (stop => UpnpGateway.DiscoverAsync(local, gateway, stop)));
        });
    }

    internal static bool PublicIPv4(IPAddress address)
    {
        if (address?.AddressFamily != AddressFamily.InterNetwork) return false;
        var ip = address.GetAddressBytes();
        return ip[0] is > 0 and < 224 and not (10 or 127) && ip is not
            ([100, >= 64 and <= 127, ..] or [169, 254, ..] or [172, >= 16 and <= 31, ..] or
             [192, 168, ..] or [192, 0, 0 or 2, _] or [192, 88, 99, _] or
             [198, 18 or 19, ..] or [198, 51, 100, _] or [203, 0, 113, _]);
    }

    private static bool RouterError(Exception e) => e is HttpRequestException or IOException or InvalidDataException
        or OperationCanceledException or SocketException or NetworkInformationException or XmlException
        or NotSupportedException or UnauthorizedAccessException;

    private async Task RunAsync(IPAddress local, int port, Func<CancellationToken, Task<UpnpGateway>> discover)
    {
        var stop = lifetime.Token;
        UpnpGateway router = null;
        bool created = false;
        bool Matches(UpnpGateway.Mapping rule) => rule?.Client == local.ToString() && rule.Port == port;
        try
        {
            router = await discover(stop);
            if (router == null) { current = new("UPNP UNAVAILABLE - LAN ONLY"); return; }
            current = new("CHECKING PORT...", Checking: true);
            while (true)
            {
                var wan = await router.ExternalAddressAsync(stop);
                if (!PublicIPv4(wan)) { current = new("ROUTER HAS NO PUBLIC IPV4 - LAN ONLY"); return; }
                var rule = await router.LookupAsync(port, stop);
                if (rule != null && (!Matches(rule) || !rule.Enabled || created && rule.Description != tag))
                {
                    current = new($"TCP PORT {port} IN USE - LAN ONLY");
                    return;
                }

                // Reuse a matching manual forward without modifying or deleting it.
                if (rule == null || created)
                {
                    stop.ThrowIfCancellationRequested();
                    created = true;
                    // Let the bounded write finish even if the player backs out. Check ownership
                    // in finally even after a timeout, since the router may have applied it.
                    await router.AddAsync(port, local, tag, LeaseSeconds, CancellationToken.None);
                    rule = await router.LookupAsync(port, stop);
                    if (!Matches(rule) || !rule.Enabled || rule.Description != tag)
                    {
                        current = new("MAPPING NOT CONFIRMED - LAN ONLY");
                        return;
                    }
                }
                current = new(created ? "UPNP MAPPED" : "PORT FORWARDED", $"{wan}:{port}");
                int lease = rule.Lease > 0 ? Math.Min(LeaseSeconds, rule.Lease) : LeaseSeconds;
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, lease / 2)), stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (UpnpGateway.Fault e)
        {
            current = new(e.Code switch
            {
                718 => $"TCP PORT {port} IN USE - LAN ONLY",
                725 => "ROUTER REQUIRES PERMANENT RULE - LAN ONLY",
                _ => $"ROUTER REFUSED UPNP ({e.Code}) - LAN ONLY"
            });
        }
        catch (Exception e) when (RouterError(e))
        {
            current = new(router == null ? "UPNP UNAVAILABLE - LAN ONLY" : "ROUTER NOT RESPONDING - LAN ONLY");
        }
        finally
        {
            if (created)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try
                {
                    var rule = await router.LookupAsync(port, timeout.Token);
                    if (Matches(rule) && rule.Description == tag)
                        await router.DeleteAsync(port, timeout.Token);
                }
                catch (Exception e) when (RouterError(e)) { } // The finite lease also expires after a crash.
            }
        }
    }

    public void Dispose() => lifetime.Cancel();
}

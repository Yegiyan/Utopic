using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Utopic;

// UPnP Internet Gateway Device (IGD). Only talk to the IPv4 gateway on the
// hosting interface, even if another device advertises a description or control URL.
internal sealed class UpnpGateway(HttpClient http, Uri control, string service)
{
    private const string WanIp = "urn:schemas-upnp-org:service:WANIPConnection:";
    private const string WanPpp = "urn:schemas-upnp-org:service:WANPPPConnection:";
    private static readonly IPEndPoint Discovery = new(IPAddress.Parse("239.255.255.250"), 1900);
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 256 * 1024
    };

    internal sealed class Fault(int code) : IOException($"UPnP error {code}")
    {
        public int Code { get; } = code;
    }

    internal sealed record Mapping(string Client, int Port, bool Enabled, string Description, int Lease);

    public static async Task<UpnpGateway> DiscoverAsync(IPAddress local, IPAddress gateway, CancellationToken stop,
        IPEndPoint searchEndpoint = null, HttpClient client = null)
    {
        searchEndpoint ??= Discovery;
        using var socket = new UdpClient(new IPEndPoint(local, 0));
        socket.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
        socket.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
        foreach (string target in new[] { "urn:schemas-upnp-org:device:InternetGatewayDevice:1", WanIp + "1",
                     WanIp + "2", WanPpp + "1" })
        {
            string search = $"M-SEARCH * HTTP/1.1\r\nHOST: {searchEndpoint}\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: {target}\r\n\r\n";
            await socket.SendAsync(Encoding.ASCII.GetBytes(search), searchEndpoint, stop);
        }
        var seen = new HashSet<Uri>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        while (seen.Count < 4)
        {
            var response = await socket.ReceiveAsync(timeout.Token);
            if (!response.RemoteEndPoint.Address.Equals(gateway) || response.Buffer.Length > 8192) continue;
            Uri location = Location(Encoding.ASCII.GetString(response.Buffer), gateway);
            if (location == null || !seen.Add(location)) continue;
            var device = await DescribeAsync(client ?? Client, location, gateway, timeout.Token);
            if (device != null) return device;
        }
        return null;
    }

    private static bool OnGateway(Uri url, IPAddress gateway) =>
        url.Scheme == Uri.UriSchemeHttp && url.UserInfo.Length == 0 && url.Host == gateway.ToString();

    internal static Uri Location(string response, IPAddress gateway)
    {
        if (!response.StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (string line in response.Split('\n'))
            if (line.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase) &&
                Uri.TryCreate(line[9..].Trim(), UriKind.Absolute, out var uri) && OnGateway(uri, gateway))
                return uri;
        return null;
    }

    private static async Task<XElement> ReadXmlAsync(HttpResponseMessage response, CancellationToken stop)
    {
        using var content = await response.Content.ReadAsStreamAsync(stop);
        using var reader = XmlReader.Create(content, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 256 * 1024
        });
        return XElement.Load(reader);
    }

    private static string Field(XElement element, string name) =>
        element.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

    internal static async Task<UpnpGateway> DescribeAsync(HttpClient client, Uri location, IPAddress gateway,
        CancellationToken stop)
    {
        using var response = await client.GetAsync(location, stop);
        response.EnsureSuccessStatusCode();
        var root = await ReadXmlAsync(response, stop);
        Uri baseUri = Uri.TryCreate(Field(root, "URLBase"), UriKind.Absolute, out var url) ? url : location;
        foreach (var entry in root.Descendants().Where(e => e.Name.LocalName == "service"))
        {
            string type = Field(entry, "serviceType");
            if (type is not (WanIp + "1" or WanIp + "2" or WanPpp + "1")) continue;
            if (Field(entry, "controlURL") is { Length: > 0 } path &&
                Uri.TryCreate(baseUri, path, out var endpoint) && OnGateway(endpoint, gateway))
                return new UpnpGateway(client, endpoint, type);
        }
        return null;
    }

    private async Task<XElement> CallAsync(string action, CancellationToken stop, params XElement[] arguments)
    {
        XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
        XNamespace ns = service;
        var envelope = new XElement(soap + "Envelope", new XAttribute(XNamespace.Xmlns + "s", soap),
            new XAttribute(soap + "encodingStyle", "http://schemas.xmlsoap.org/soap/encoding/"),
            new XElement(soap + "Body", new XElement(ns + action, new XAttribute(XNamespace.Xmlns + "u", ns), arguments)));
        using var request = new HttpRequestMessage(HttpMethod.Post, control);
        request.Headers.Add("SOAPAction", $"\"{service}#{action}\"");
        request.Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml");
        using var response = await http.SendAsync(request, stop);
        var body = (await ReadXmlAsync(response, stop)).Element(soap + "Body");
        if (body?.Element(soap + "Fault") is XElement fault)
        {
            string error = fault.Descendants().FirstOrDefault(e => e.Name.LocalName == "errorCode")?.Value;
            throw new Fault(int.TryParse(error, out int code) ? code : 0);
        }
        response.EnsureSuccessStatusCode();
        return body?.Element(ns + (action + "Response")) ?? throw new InvalidDataException();
    }

    public async Task<IPAddress> ExternalAddressAsync(CancellationToken stop)
    {
        var result = await CallAsync("GetExternalIPAddress", stop);
        return IPAddress.TryParse(Field(result, "NewExternalIPAddress"), out var address) ? address : null;
    }

    private static XElement[] Key(int port) =>
        [new("NewRemoteHost", ""), new("NewExternalPort", port), new("NewProtocol", "TCP")];

    public async Task<Mapping> LookupAsync(int port, CancellationToken stop)
    {
        try
        {
            var result = await CallAsync("GetSpecificPortMappingEntry", stop, Key(port));
            if (!int.TryParse(Field(result, "NewInternalPort"), out int target)) throw new InvalidDataException();
            int.TryParse(Field(result, "NewLeaseDuration"), NumberStyles.None, CultureInfo.InvariantCulture, out int lease);
            return new Mapping(Field(result, "NewInternalClient"), target, Field(result, "NewEnabled") is "1" or "true",
                Field(result, "NewPortMappingDescription"), lease);
        }
        catch (Fault e) when (e.Code == 714) { return null; } // NoSuchEntryInArray
    }

    public Task AddAsync(int port, IPAddress local, string tag, int seconds, CancellationToken stop) =>
        CallAsync("AddPortMapping", stop, [.. Key(port), new("NewInternalPort", port),
            new("NewInternalClient", local.ToString()), new("NewEnabled", 1),
            new("NewPortMappingDescription", tag), new("NewLeaseDuration", seconds)]);

    public Task DeleteAsync(int port, CancellationToken stop) => CallAsync("DeletePortMapping", stop, Key(port));
}

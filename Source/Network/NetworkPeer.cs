using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Utopic;

// Socket tasks only transfer messages. The game thread owns seats, menus and simulation.
internal sealed class NetworkPeer : IDisposable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true, IgnoreReadOnlyProperties = true, MaxDepth = 12
    };
    private const int MaxPacket = 8192;
    private readonly Channel<NetworkMessage> incoming = Channel.CreateBounded<NetworkMessage>(256);
    private readonly Channel<NetworkMessage> outgoing = Channel.CreateBounded<NetworkMessage>(256);
    private readonly CancellationTokenSource lifetime = new();
    private readonly SslStream stream;
    public string Name { get; }
    public int LobbySeat { get; set; } = -1;
    public bool Ready { get; set; }
    public bool Closed => incoming.Reader.Completion.IsCompleted;

    public NetworkPeer(SslStream stream, string name)
    {
        this.stream = stream;
        Name = name;
        _ = ReceiveAsync();
        _ = SendAsync();
    }

    public static bool ConnectionError(Exception e) => e is IOException or InvalidDataException or
        SocketException or OperationCanceledException or AuthenticationException or ObjectDisposedException or
        JsonException or CryptographicException or NotSupportedException;

    public static string Fingerprint(X509Certificate cert) =>
        cert.GetCertHashString(HashAlgorithmName.SHA256)[..NetworkInvite.FingerprintLength];

    public static async Task<NetworkPeer> JoinAsync(NetworkInvite invite, string name, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        SslStream tls = null;
        try
        {
            await socket.ConnectAsync(invite.Host, invite.Port, timeout.Token).ConfigureAwait(false);
            tls = new SslStream(new NetworkStream(socket, ownsSocket: true), false,
                (_, cert, _, _) => cert != null && Fingerprint(cert) == invite.Fingerprint);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "Utopic"
            }, timeout.Token).ConfigureAwait(false);
            var peer = new NetworkPeer(tls, name);
            peer.Send(new Hello(Hello.Protocol, invite.Token, name));
            return peer;
        }
        catch
        {
            tls?.Dispose();
            socket.Dispose();
            throw;
        }
    }

    internal static async Task<NetworkMessage> ReadAsync(Stream stream, CancellationToken cancel)
    {
        var prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix, cancel).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32BigEndian(prefix);
        if (length is <= 0 or > MaxPacket) throw new InvalidDataException();
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, cancel).ConfigureAwait(false);
        return JsonSerializer.Deserialize<NetworkMessage>(bytes, Json) ?? throw new InvalidDataException();
    }

    internal static async Task WriteAsync(Stream stream, NetworkMessage message, CancellationToken cancel)
    {
        // Send the length and payload in one TLS record, including on idle ticks.
        using var packet = new MemoryStream(256);
        packet.Position = 4;
        JsonSerializer.Serialize(packet, message, Json);
        int length = (int)packet.Length;
        if (length - 4 > MaxPacket) throw new InvalidDataException();
        var bytes = packet.GetBuffer();
        BinaryPrimitives.WriteInt32BigEndian(bytes, length - 4);
        await stream.WriteAsync(bytes.AsMemory(0, length), cancel).ConfigureAwait(false);
    }

    public void Send(NetworkMessage message)
    {
        if (!outgoing.Writer.TryWrite(message)) lifetime.Cancel();
    }

    public bool TryRead(out NetworkMessage message) => incoming.Reader.TryRead(out message);

    private async Task ReceiveAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        try
        {
            while (true)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                var message = await ReadAsync(stream, timeout.Token).ConfigureAwait(false);
                if (message is Signal { Value: NetworkSignal.Heartbeat }) continue;
                if (!incoming.Writer.TryWrite(message)) break;
            }
        }
        catch (Exception e) when (ConnectionError(e)) { }
        finally
        {
            incoming.Writer.TryComplete();
            lifetime.Cancel();
        }
    }

    private async Task SendAsync()
    {
        try
        {
            await foreach (var message in outgoing.Reader.ReadAllAsync(lifetime.Token).ConfigureAwait(false))
                await WriteAsync(stream, message, lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (ConnectionError(e)) { }
        finally
        {
            lifetime.Cancel();
            stream.Dispose();
        }
    }

    // Drain final frames and refusal messages, but never wait on a socket in Update.
    public void Dispose()
    {
        outgoing.Writer.TryComplete();
        lifetime.CancelAfter(TimeSpan.FromSeconds(2));
    }
}

internal sealed class NetworkListener : IDisposable
{
    private readonly TcpListener listener;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Channel<NetworkPeer> arrivals = Channel.CreateBounded<NetworkPeer>(8);
    private readonly SemaphoreSlim handshakes = new(8);
    private readonly X509Certificate2 certificate;
    private readonly string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
    public string Code => NetworkInvite.EncodeCode(NetworkPeer.Fingerprint(certificate), token);
    public int Port { get; }
    public bool Closed => arrivals.Reader.Completion.IsCompleted;

    public NetworkListener(int port)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Utopic", key, HashAlgorithmName.SHA256);
        var now = DateTimeOffset.UtcNow;
        using var generated = request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(1));
        // Windows Schannel needs a key container. The default import releases
        // the temporary key when the certificate is disposed.
        certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);
        listener = TcpListener.Create(port);
        try
        {
            listener.Start(8);
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = AcceptAsync();
        }
        catch
        {
            listener.Dispose();
            certificate.Dispose();
            throw;
        }
    }

    public static string LocalAddress() => LocalRoute().Address.ToString();

    // The mapping and SSDP request must use the same interface as the LAN invite.
    public static (IPAddress Address, IPAddress Gateway) LocalRoute()
    {
        IPAddress address = null;
        try
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                var properties = card.GetIPProperties();
                IPAddress gateway = null;
                foreach (var route in properties.GatewayAddresses)
                    if (route.Address.AddressFamily == AddressFamily.InterNetwork && !route.Address.Equals(IPAddress.Any))
                    {
                        gateway = route.Address;
                        break;
                    }
                foreach (var entry in properties.UnicastAddresses)
                {
                    if (entry.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    address ??= entry.Address;
                    if (gateway != null) return (entry.Address, gateway);
                }
            }
        }
        catch (NetworkInformationException) { }
        catch (PlatformNotSupportedException) { }
        return (address ?? IPAddress.Loopback, null);
    }

    public bool TryAccept(out NetworkPeer peer) => arrivals.Reader.TryRead(out peer);

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var socket = await listener.AcceptSocketAsync(lifetime.Token).ConfigureAwait(false);
                if (handshakes.Wait(0)) _ = AuthenticateAsync(socket);
                else socket.Dispose();
            }
        }
        catch (Exception e) when (NetworkPeer.ConnectionError(e)) { }
        finally { arrivals.Writer.TryComplete(); }
    }

    private async Task AuthenticateAsync(Socket socket)
    {
        SslStream tls = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            socket.NoDelay = true;
            tls = new SslStream(new NetworkStream(socket, ownsSocket: true));
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate
            }, timeout.Token).ConfigureAwait(false);
            if (await NetworkPeer.ReadAsync(tls, timeout.Token).ConfigureAwait(false) is not Hello hello ||
                !Hello.ValidName(hello.Name)) return;
            if (hello.Version != Hello.Protocol || hello.Token != token)
            {
                var reason = hello.Version != Hello.Protocol ? NetworkSignal.WrongVersion : NetworkSignal.WrongCode;
                await NetworkPeer.WriteAsync(tls, new Signal(reason), timeout.Token).ConfigureAwait(false);
                return;
            }
            var peer = new NetworkPeer(tls, hello.Name);
            tls = null;
            socket = null;
            if (!arrivals.Writer.TryWrite(peer)) peer.Dispose();
        }
        catch (Exception e) when (NetworkPeer.ConnectionError(e)) { }
        finally
        {
            tls?.Dispose();
            socket?.Dispose();
            handshakes.Release();
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        listener.Dispose();
        arrivals.Writer.TryComplete();
        while (TryAccept(out var peer)) peer.Dispose();
        certificate.Dispose();
    }
}

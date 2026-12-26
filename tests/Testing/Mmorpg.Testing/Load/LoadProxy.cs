using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace Mmorpg.Testing.Load;

// The deployed proxy in a container of its own: the image, the Caddyfile and the TLS of the
// production-like stack, with only the addresses of the services replaced. Clients trust exactly the
// certificate authority that this container made.
public sealed partial class LoadProxy : IAsyncDisposable
{
    public const string DirectoryUpstreams = "directory-service:8080 directory-service-2:8080";
    public const string SocialUpstreams = "{$SOCIAL_SERVICES:social-service:8080}";

    // A sampler outside finds the container by this.
    public const string NamePrefix = "shooter-mmo-proxy-";

    private const string RootCertificate = "/data/caddy/pki/authorities/local/root.crt";
    private const int Attempts = 150;
    private readonly X509Certificate2 root;

    private LoadProxy(string container, int port, X509Certificate2 root)
    {
        Container = container;
        Port = port;
        this.root = root;
    }

    public string Container { get; }
    public int Port { get; }
    public Uri Address => new($"https://localhost:{Port}");
    public Uri SocketAddress => new($"wss://localhost:{Port}/social");

    // The ports of the services replace the names in the Caddyfile, which is written to the folder of
    // the run.
    public static async Task<LoadProxy> StartAsync(string folder, string upstreams, IEnumerable<int> ports, CancellationToken ct)
    {
        var deploy = Path.Combine(RepositoryPaths.Root, "deploy");
        var file = Path.GetFullPath(Path.Combine(folder, "Caddyfile"));
        await File.WriteAllTextAsync(file, ReplaceUpstreams(
            await File.ReadAllTextAsync(Path.Combine(deploy, "Caddyfile"), ct), upstreams, ports), ct);
        var image = ImageOf(await File.ReadAllTextAsync(Path.Combine(deploy, "docker-compose.production-like.yml"), ct));
        var container = $"{NamePrefix}{Guid.NewGuid():N}"[..(NamePrefix.Length + 8)];
        try
        {
            await LoadContainer.RunAsync(
            [
                "run", "--detach", "--name", container, "--publish", "127.0.0.1::8443",
                "--read-only", "--cap-drop", "ALL", "--security-opt", "no-new-privileges:true", "--tmpfs", "/tmp",
                "--log-driver", "json-file", "--log-opt", "max-size=20m", "--log-opt", "max-file=5",
                "--volume", $"{file}:/etc/caddy/Caddyfile:ro", "--volume", "/data", "--volume", "/config",
                image, "caddy", "run", "--config", "/etc/caddy/Caddyfile", "--adapter", "caddyfile"
            ], ct);
            var published = await LoadContainer.RunAsync(["port", container, "8443/tcp"], ct);
            var port = int.Parse(published.Trim().Split(':')[^1], CultureInfo.InvariantCulture);
            var proxy = new LoadProxy(container, port, await ReadRootAsync(container, ct));
            await proxy.WaitUntilReadyAsync(ct);
            return proxy;
        }
        catch (Exception failure)
        {
            var (_, output, error) = await LoadContainer.TryAsync(["logs", "--tail", "20", container], CancellationToken.None);
            await RemoveAsync(container);
            throw new InvalidOperationException($"The proxy did not start. {output}{error}", failure);
        }
    }

    public static string ReplaceUpstreams(string caddyfile, string upstreams, IEnumerable<int> ports)
    {
        ArgumentNullException.ThrowIfNull(caddyfile);
        return caddyfile.Contains(upstreams, StringComparison.Ordinal)
            ? caddyfile.Replace(upstreams, string.Join(' ', ports.Select(port => $"host.docker.internal:{port}")), StringComparison.Ordinal)
            : throw new InvalidOperationException($"deploy/Caddyfile no longer names \"{upstreams}\", so the proxy cannot be pointed at the services under test.");
    }

    public static string ImageOf(string compose) =>
        Image().Match(compose) is { Success: true } match
            ? match.Groups[1].Value
            : throw new InvalidOperationException("deploy/docker-compose.production-like.yml names no caddy image.");

    public static LoadProxyUse? Use(LoadContainer.Counters? before, LoadContainer.Counters? after) =>
        before is { } first && after is { } last
            ? new LoadProxyUse(
                Math.Round(last.ProcessorSeconds - first.ProcessorSeconds, 2),
                last.ProcessorsSince(first),
                Math.Round(last.Bytes / 1048576d, 1))
            : null;

    // Every connection goes to the proxy and accepts only its certificate. Not by the name localhost,
    // whose address of version 6 nothing listens at: Windows waits two seconds for it.
    public SocketsHttpHandler CreateHandler() => new()
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        SslOptions = CreateSslOptions(),
        ConnectCallback = async (_, ct) =>
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(IPAddress.Loopback, Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    };

    public SslClientAuthenticationOptions CreateSslOptions()
    {
        var policy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            // The local authority publishes no list of revoked certificates.
            RevocationMode = X509RevocationMode.NoCheck
        };
        policy.CustomTrustStore.Add(root);
        return new SslClientAuthenticationOptions { TargetHost = "localhost", CertificateChainPolicy = policy };
    }

    public Task<LoadContainer.Counters?> ReadAsync(CancellationToken ct) => LoadContainer.ReadAsync(Container, ct);

    public async ValueTask DisposeAsync()
    {
        await RemoveAsync(Container);
        root.Dispose();
    }

    private static async Task<X509Certificate2> ReadRootAsync(string container, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var (exitCode, output, error) = await LoadContainer.TryAsync(["exec", container, "cat", RootCertificate], ct);
            if (exitCode == 0 && output.Contains("END CERTIFICATE", StringComparison.Ordinal))
            {
                return X509Certificate2.CreateFromPem(output);
            }

            if (attempt == Attempts)
            {
                throw new InvalidOperationException($"The proxy made no certificate authority: {error.Trim()}");
            }

            await Task.Delay(100, ct);
        }
    }

    // The proxy itself refuses what only services may ask, so this needs no service to answer.
    private async Task WaitUntilReadyAsync(CancellationToken ct)
    {
        using var http = new HttpClient(CreateHandler()) { BaseAddress = Address };
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var answer = await http.GetAsync("/internal", ct);
                Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
                return;
            }
            catch (HttpRequestException) when (attempt < Attempts)
            {
                await Task.Delay(100, ct);
            }
        }
    }

    // With the volumes that the container made for itself.
    private static Task RemoveAsync(string container) =>
        LoadContainer.TryAsync(["rm", "--force", "--volumes", container], CancellationToken.None);

    [GeneratedRegex(@"image:\s*(caddy:\S+)")]
    private static partial Regex Image();
}

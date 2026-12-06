using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using OxyKit.Flow.Features.Jobs;
using OxyKit.Flow.Infrastructure;
using OxyKit.Observability;

namespace OxyKit.Flow.Services;

public sealed class JobWebhookDispatcher(
    IHttpClientFactory httpClientFactory,
    IOptions<WebhookOptions> options,
    ILogger<JobWebhookDispatcher> logger
) : IJobWebhookDispatcher
{
    public const string HttpClientName = "oxykit-flow-webhooks";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task NotifyTerminalAsync(
        Job job,
        IReadOnlyList<JobDelivery> deliveries,
        CancellationToken cancellationToken = default
    )
    {
        var url = ResolveUrl(job, options.Value);
        if (url is null)
            return;

        // Re-check at dispatch (covers DefaultUrl and any stale job URL).
        var validationError = ValidateWebhookUrl(url);
        if (validationError is not null)
        {
            logger.LogWarning(
                "Webhook for job {JobId} skipped: {Reason} ({Url})",
                job.Id,
                validationError,
                url
            );
            return;
        }

        var payload = JobResponse.From(job, deliveries);
        var body = JsonSerializer.Serialize(payload, JsonOptions);
        var content = new StringContent(body, Encoding.UTF8, "application/json");

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };

        var correlationId = CorrelationContext.Current;
        if (!string.IsNullOrWhiteSpace(correlationId))
            request.Headers.TryAddWithoutValidation("X-Correlation-Id", correlationId);

        var secret = options.Value.SigningSecret;
        if (!string.IsNullOrWhiteSpace(secret))
        {
            var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
            var hex = Convert.ToHexString(hash).ToLowerInvariant();
            request.Headers.TryAddWithoutValidation("X-OxyKit-Flow-Signature", $"sha256={hex}");
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Webhook for job {JobId} returned {StatusCode} ({Url})",
                    job.Id,
                    (int)response.StatusCode,
                    url
                );
            }
            else
            {
                logger.LogInformation(
                    "Webhook for job {JobId} delivered ({Status})",
                    job.Id,
                    job.Status
                );
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Webhook for job {JobId} failed ({Url})", job.Id, url);
        }
    }

    public static string? ResolveUrl(Job job, WebhookOptions opts)
    {
        if (!string.IsNullOrWhiteSpace(job.WebhookUrl))
            return job.WebhookUrl.Trim();
        if (!string.IsNullOrWhiteSpace(opts.DefaultUrl))
            return opts.DefaultUrl.Trim();
        return null;
    }

    /// <summary>Returns null when valid; otherwise a validation error description.</summary>
    public static string? ValidateWebhookUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        if (
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        )
        {
            return "webhookUrl must be an absolute http or https URL.";
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return "webhookUrl must not include credentials.";

        var host = uri.IdnHost;
        if (string.IsNullOrWhiteSpace(host))
            return "webhookUrl host is invalid.";

        if (IsBlockedHostName(host))
            return "webhookUrl must not target loopback, private, or link-local addresses.";

        // Literal IPs checked here; hostname → private IP is blocked at connect time
        // (CreateSafeHandler) so create-time validation stays offline-friendly.
        if (IPAddress.TryParse(host, out var literal) && IsBlockedAddress(literal))
            return "webhookUrl must not target loopback, private, or link-local addresses.";

        return null;
    }

    /// <summary>
    /// HttpClient handler that blocks redirects and refuses private/loopback connect targets
    /// (defense in depth against DNS rebinding after validation).
    /// </summary>
    public static HttpMessageHandler CreateSafeHandler()
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectCallback = async (context, cancellationToken) =>
            {
                var host = context.DnsEndPoint.Host;
                if (IsBlockedHostName(host))
                    throw new HttpRequestException("Webhook host is not allowed.");

                IPAddress[] addresses;
                if (IPAddress.TryParse(host, out var literal))
                {
                    addresses = [literal];
                }
                else
                {
                    addresses = await Dns.GetHostAddressesAsync(host, cancellationToken)
                        .ConfigureAwait(false);
                }

                Exception? last = null;
                foreach (var address in addresses)
                {
                    if (IsBlockedAddress(address))
                    {
                        last = new HttpRequestException(
                            "Webhook host resolved to a blocked address."
                        );
                        continue;
                    }

                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    try
                    {
                        await socket
                            .ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken)
                            .ConfigureAwait(false);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex)
                    {
                        socket.Dispose();
                        last = ex;
                    }
                }

                throw last
                    ?? new HttpRequestException("Webhook host could not be connected.");
            },
        };
    }

    private static bool IsBlockedHostName(string host)
    {
        if (
            host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("metadata.google.internal", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        return false;
    }

    public static bool IsBlockedAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
            return true;

        if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal)
            return true;

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            address = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;

        var bytes = address.GetAddressBytes();
        // 0.0.0.0/8
        if (bytes[0] == 0)
            return true;
        // 10.0.0.0/8
        if (bytes[0] == 10)
            return true;
        // 127.0.0.0/8 (also covered by IsLoopback)
        if (bytes[0] == 127)
            return true;
        // 169.254.0.0/16 (link-local / cloud metadata)
        if (bytes[0] == 169 && bytes[1] == 254)
            return true;
        // 172.16.0.0/12
        if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
            return true;
        // 192.168.0.0/16
        if (bytes[0] == 192 && bytes[1] == 168)
            return true;
        // 100.64.0.0/10 (CGNAT)
        if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
            return true;

        return false;
    }
}

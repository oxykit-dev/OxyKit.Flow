using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using OxyKit.Flow.Common;
using FlowSecurityOptions = OxyKit.Flow.Services.SecurityOptions;

namespace OxyKit.Flow.Security;

/// <summary>
/// Shared-secret API key authentication (header from <see cref="FlowSecurityOptions"/>).
/// Machine callers get an Admin role so they pass the same policies as JWT admins.
/// </summary>
public sealed class ApiKeyAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<FlowSecurityOptions> securityOptions
) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Context.GetEndpoint()?.Metadata.OfType<AllowAnonymousAttribute>().Any() == true)
            return Task.FromResult(AuthenticateResult.NoResult());

        var settings = securityOptions.Value;
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
            return Task.FromResult(AuthenticateResult.Fail("Flow API key is not configured."));

        if (
            !Request.Headers.TryGetValue(settings.ApiKeyHeader, out var provided)
            || !ApiKeysMatch(provided.ToString(), settings.ApiKey)
        )
        {
            return Task.FromResult(AuthenticateResult.Fail("Unauthorized."));
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.Name, "flow-api-key"),
                new Claim(ClaimTypes.Role, "Admin"),
            ],
            AuthSchemeNames.ApiKey
        );
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), AuthSchemeNames.ApiKey);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    /// <summary>
    /// Hash first so <see cref="CryptographicOperations.FixedTimeEquals"/> always compares
    /// equal-length digests (no length oracle).
    /// </summary>
    private static bool ApiKeysMatch(string provided, string expected)
    {
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(providedHash, expectedHash);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Claims;

namespace Rinsen.IdentityProvider.Outback;

/// <summary>
/// OIDC-011: the concrete back-channel logout notifier (OIDC Back-Channel
/// Logout 1.0). When an End-User session ends, it signs a <c>logout_token</c>
/// (JWT) and POSTs it to each client's registered <c>backchannel_logout_uri</c>
/// so the Relying Party can tear down its own session.
/// </summary>
/// <remarks>
/// The token carries the standard claims: <c>iss</c> (the OpenID Provider's
/// base URL), <c>sub</c> (the End-User's subject), <c>aud</c> (the client
/// identifier), <c>sid</c> (the session identifier, when present) and
/// <c>events</c> (signalling the backchannel-logout event). Delivery failures
/// are logged and retried (up to <see cref="MaxDeliveryAttempts"/> attempts per
/// URI).
/// </remarks>
public class BackchannelLogoutNotifier : IBackchannelLogoutNotifier
{
    /// <summary>
    /// The event URI carried in the <c>events</c> claim of the logout token
    /// (OIDC Back-Channel Logout 1.0).
    /// </summary>
    public const string BackchannelLogoutEventUri = "http://schemas.openid.net/event/backchannel-logout";

    /// <summary>
    /// The number of delivery attempts made per backchannel_logout_uri before
    /// the failure is logged as final.
    /// </summary>
    private const int MaxDeliveryAttempts = 3;

    private readonly OutbackDbContext _outbackDbContext;
    private readonly ITokenSigningAccessor _tokenSigningAccessor;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<BackchannelLogoutNotifier> _logger;

    public BackchannelLogoutNotifier(OutbackDbContext outbackDbContext,
        ITokenSigningAccessor tokenSigningAccessor,
        IHttpClientFactory httpClientFactory,
        IHttpContextAccessor httpContextAccessor,
        ILogger<BackchannelLogoutNotifier> logger)
    {
        _outbackDbContext = outbackDbContext;
        _tokenSigningAccessor = tokenSigningAccessor;
        _httpClientFactory = httpClientFactory;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    /// <summary>
    /// The issuer (base URL) used in the <c>iss</c> claim of the logout token.
    /// When null, the issuer is derived from the current HTTP request. Settable
    /// for testing.
    /// </summary>
    public string? Issuer { get; set; }

    public async Task NotifySessionEndedAsync(string subjectId, string? sessionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(subjectId))
        {
            return;
        }

        // OIDC Back-Channel Logout 1.0: the logout_token MUST carry a valid
        // iss claim. If the issuer cannot be resolved (no Issuer configured and
        // no HTTP context), fail closed: log and skip rather than emit a token
        // with an empty iss that every validating Relying Party would reject.
        var issuer = ResolveIssuer();

        if (string.IsNullOrEmpty(issuer))
        {
            _logger.LogWarning(
                "Back-channel logout for subject {SubjectId} skipped: the issuer could not be resolved. Configure the Issuer property when notifying outside an HTTP request context.",
                subjectId);
            return;
        }

        // Find the active clients that have at least one non-deleted
        // backchannel_logout_uri registered.
        var clients = await _outbackDbContext.Clients
            .Where(c => c.Active && c.Deleted == null)
            .Include(c => c.BackchannelLogoutUris)
            .ToListAsync(cancellationToken);

        var targets = clients
            .Select(c => new
            {
                ClientId = c.ClientId,
                Uris = c.BackchannelLogoutUris
                    .Where(u => u.Deleted == null && !string.IsNullOrEmpty(u.BackchannelLogoutUri))
                    .Select(u => u.BackchannelLogoutUri)
                    .ToList(),
            })
            .Where(t => t.Uris.Count > 0)
            .ToList();

        if (targets.Count == 0)
        {
            _logger.LogDebug("No clients with a backchannel_logout_uri; no back-channel logout notifications sent for subject {SubjectId}", subjectId);
            return;
        }

        var key = await _tokenSigningAccessor.GetSigningSecurityKey();
        var tokenHandler = new JsonWebTokenHandler();

        foreach (var target in targets)
        {
            var token = CreateLogoutToken(tokenHandler, key, target.ClientId, subjectId, sessionId, issuer);

            foreach (var uri in target.Uris)
            {
                // Defense in depth: URIs registered before validation was
                // introduced (or via a path that bypasses it) are re-checked
                // here, at the point where the outbound request would actually
                // be made.
                if (!BackchannelLogoutUriValidator.TryValidate(uri, out var validationError))
                {
                    _logger.LogWarning(
                        "Back-channel logout to {Uri} for client {ClientId} skipped: {Error}",
                        uri, target.ClientId, validationError);
                    continue;
                }

                await PostLogoutTokenAsync(uri, token, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Creates the signed <c>logout_token</c> (OIDC Back-Channel Logout 1.0). It
    /// carries <c>iss</c>, <c>sub</c>, <c>aud</c>, <c>events</c> (the
    /// backchannel-logout event) and, when a session identifier is present,
    /// <c>sid</c>. It is signed with the OpenID Provider's signing key (ES256),
    /// the same key used for ID tokens.
    /// </summary>
    internal static string CreateLogoutToken(JsonWebTokenHandler tokenHandler, SecurityKeyWithAlgorithm key, string clientId, string subjectId, string? sessionId, string issuer)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = null,
            TokenType = null,
            Issuer = issuer,
            Audience = clientId,
            IssuedAt = DateTime.UtcNow,
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key.SecurityKey, key.Algorithm),
        };

        descriptor.Claims = new Dictionary<string, object>
        {
            { StandardClaims.Subject, subjectId },
            // The events claim signals the backchannel-logout event to the
            // Relying Party: a JSON object keyed by the event URI, whose value is
            // an (empty) JSON object. An empty dictionary serializes to {}.
            { StandardClaims.Events, new Dictionary<string, object> { { BackchannelLogoutEventUri, new Dictionary<string, object>() } } },
        };

        if (!string.IsNullOrEmpty(sessionId))
        {
            descriptor.Claims.Add(StandardClaims.SessionId, sessionId);
        }

        return tokenHandler.CreateToken(descriptor);
    }

    /// <summary>
    /// POSTs the logout token to the backchannel_logout_uri as an
    /// <c>application/x-www-form-urlencoded</c> form with a single
    /// <c>logout_token</c> field (OIDC Back-Channel Logout 1.0). Retries up to
    /// <see cref="MaxDeliveryAttempts"/> times, logging each failure; a final
    /// failure is logged at warning level and does not propagate.
    /// </summary>
    private async Task PostLogoutTokenAsync(string uri, string token, CancellationToken cancellationToken)
    {
        var httpClient = _httpClientFactory.CreateClient();

        Exception? lastException = null;

        for (var attempt = 1; attempt <= MaxDeliveryAttempts; attempt++)
        {
            using var form = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("logout_token", token) });

            try
            {
                using var response = await httpClient.PostAsync(uri, form, cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Back-channel logout token delivered to {Uri} (attempt {Attempt})", uri, attempt);
                    return;
                }

                _logger.LogWarning("Back-channel logout token to {Uri} returned {StatusCode} (attempt {Attempt}/{Max})", uri, (int)response.StatusCode, attempt, MaxDeliveryAttempts);
            }
            catch (Exception ex)
            {
                lastException = ex;
                _logger.LogWarning(ex, "Back-channel logout token to {Uri} threw (attempt {Attempt}/{Max})", uri, attempt, MaxDeliveryAttempts);
            }
        }

        _logger.LogWarning(lastException, "Back-channel logout token delivery to {Uri} failed after {Max} attempts", uri, MaxDeliveryAttempts);
    }

    /// <summary>
    /// Resolves the issuer for the <c>iss</c> claim, or null when it cannot be
    /// determined (no <see cref="Issuer"/> configured and no HTTP context).
    /// </summary>
    private string? ResolveIssuer()
    {
        if (!string.IsNullOrEmpty(Issuer))
        {
            return Issuer;
        }

        var httpContext = _httpContextAccessor?.HttpContext;

        if (httpContext is not null)
        {
            return httpContext.Request.Scheme + "://" + httpContext.Request.Host.ToString();
        }

        return null;
    }
}

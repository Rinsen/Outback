using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Rinsen.IdentityProvider.Outback;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Claims;
using Xunit;

namespace Rinsen.IdentityProvider.Tests
{
    /// <summary>
    /// OIDC-011: the <see cref="BackchannelLogoutNotifier"/> signs a
    /// <c>logout_token</c> (OIDC Back-Channel Logout 1.0) and POSTs it to each
    /// client's registered <c>backchannel_logout_uri</c>. The token carries
    /// <c>iss</c>, <c>sub</c>, <c>aud</c>, <c>events</c> and, when present,
    /// <c>sid</c>. Delivery is retried and failures are logged, never thrown.
    /// </summary>
    public class BackchannelLogoutNotifierTests
    {
        private const string Issuer = "https://op.example";
        private const string ClientId = "bc-logout-client";
        private const string SubjectId = "11111111-2222-3333-4444-555555555555";
        private const string SessionId = "a-session-id";
        private const string BackchannelLogoutUri = "https://rp.example/backchannel-logout";
        private const string BackchannelLogoutEventUri = "http://schemas.openid.net/event/backchannel-logout";

        [Fact]
        public async Task NotifySessionEndedAsync_SendsSignedTokenToBackchannelLogoutUri()
        {
            // Arrange
            var (notifier, handler, signingAccessor, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri });

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            // Assert: exactly one POST to the registered URI, as a form with a logout_token field.
            var request = Assert.Single(handler.Requests);
            Assert.Equal(BackchannelLogoutUri, request.Uri);
            Assert.Equal("application/x-www-form-urlencoded", request.ContentType);

            var token = Assert.Single(ParseForm(request.Body)).Value;

            // The token is a valid ES256 JWT signed with the provider's key.
            await ValidateSignatureAsync(token, signingAccessor);

            // ... and it is signed with ES256.
            Assert.Equal("ES256", DecodeHeader(token).GetProperty("alg").GetString());

            // ... and it carries the expected claims.
            var payload = DecodePayload(token);
            Assert.Equal(Issuer, payload.GetProperty(StandardClaims.Issuer).GetString());
            Assert.Equal(SubjectId, payload.GetProperty(StandardClaims.Subject).GetString());
            Assert.Equal(ClientId, GetAudience(payload));
            Assert.Equal(SessionId, payload.GetProperty(StandardClaims.SessionId).GetString());

            // The events claim signals the backchannel-logout event.
            var events = payload.GetProperty(StandardClaims.Events);
            Assert.Equal(JsonValueKind.Object, events.ValueKind);
            Assert.True(events.TryGetProperty(BackchannelLogoutEventUri, out _), "the events claim must carry the backchannel-logout event URI");
        }

        [Fact]
        public async Task NotifySessionEndedAsync_NoSessionId_OmitsSidClaim()
        {
            // Arrange
            var (notifier, handler, signingAccessor, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri });

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, sessionId: null);

            // Assert
            var request = Assert.Single(handler.Requests);
            var token = ParseForm(request.Body).Single().Value;

            await ValidateSignatureAsync(token, signingAccessor);

            var payload = DecodePayload(token);
            Assert.Equal(Issuer, payload.GetProperty(StandardClaims.Issuer).GetString());
            Assert.Equal(SubjectId, payload.GetProperty(StandardClaims.Subject).GetString());
            Assert.False(payload.TryGetProperty(StandardClaims.SessionId, out _), "the sid claim must be omitted when no session id is present");
        }

        [Fact]
        public async Task NotifySessionEndedAsync_MultipleUris_SendsToEach()
        {
            // Arrange
            var secondUri = "https://rp2.example/backchannel-logout";
            var (notifier, handler, _, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri, secondUri });

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            // Assert: one POST per registered URI
            var uris = handler.Requests.Select(m => m.Uri).OrderBy(m => m, StringComparer.Ordinal).ToArray();
            Assert.Equal(2, uris.Length);
            Assert.Contains(BackchannelLogoutUri, uris);
            Assert.Contains(secondUri, uris);
        }

        [Fact]
        public async Task NotifySessionEndedAsync_NoBackchannelLogoutUri_SendsNothing()
        {
            // Arrange: the client has no backchannel_logout_uri
            var (notifier, handler, _, _) = await CreateNotifierAsync(backchannelLogoutUris: Array.Empty<string>());

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            // Assert
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task NotifySessionEndedAsync_InactiveClient_SendsNothing()
        {
            // Arrange: the client is not active
            var (notifier, handler, _, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri }, active: false);

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            // Assert
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task NotifySessionEndedAsync_DeletedBackchannelLogoutUri_SendsNothing()
        {
            // Arrange: the backchannel_logout_uri is soft-deleted
            var (notifier, handler, _, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri }, deletedUri: true);

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            // Assert
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task NotifySessionEndedAsync_EmptySubjectId_SendsNothing()
        {
            // Arrange
            var (notifier, handler, _, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri });

            // Act
            await notifier.NotifySessionEndedAsync(string.Empty, SessionId);

            // Assert
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task NotifySessionEndedAsync_TransientFailure_RetriesAndDelivers()
        {
            // Arrange: the first attempt fails, the second succeeds
            var (notifier, handler, _, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri });
            handler.FailFirstN = 1;

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            // Assert: two attempts (one failure + one success)
            Assert.Equal(2, handler.Requests.Count);
        }

        [Fact]
        public async Task NotifySessionEndedAsync_PersistentFailure_RetriesThenGivesUpWithoutThrowing()
        {
            // Arrange: every attempt fails
            var (notifier, handler, _, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri });
            handler.AlwaysFail = true;

            // Act + Assert: the delivery is retried (3 attempts) and the failure is
            // swallowed (logged), never thrown.
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            Assert.Equal(3, handler.Requests.Count);
        }

        [Fact]
        public async Task NotifySessionEndedAsync_MultipleClients_SendsToEachClientUris()
        {
            // Arrange: a second active client with its own backchannel_logout_uri
            var secondUri = "https://second-rp.example/backchannel-logout";
            var (notifier, handler, _, options) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri });

            await using (var context = new OutbackDbContext(options))
            {
                var now = DateTimeOffset.UtcNow;
                var secondClient = new OutbackClient
                {
                    ClientId = "second-client",
                    Active = true,
                    Name = "Second client",
                    ClientType = ClientType.Public,
                    Created = now,
                    Updated = now,
                };
                context.Clients.Add(secondClient);
                context.ClientBackchannelLogoutUris.Add(new OutbackClientBackchannelLogoutUri
                {
                    Client = secondClient,
                    BackchannelLogoutUri = secondUri,
                    Created = now,
                    Updated = now,
                });
                await context.SaveChangesAsync();
            }

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            // Assert: both clients' URIs received the token
            var uris = handler.Requests.Select(m => m.Uri).ToArray();
            Assert.Contains(BackchannelLogoutUri, uris);
            Assert.Contains(secondUri, uris);
        }

        [Fact]
        public async Task NotifySessionEndedAsync_NoIssuer_NoHttpContext_SendsNothing()
        {
            // Arrange: no Issuer configured and no HTTP context, so the issuer
            // cannot be resolved. The notifier must fail closed rather than
            // emit a token with an empty iss claim.
            var (notifier, handler, _, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri }, issuer: null);

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            // Assert: no outbound request, no token with an empty iss.
            Assert.Empty(handler.Requests);
        }

        [Fact]
        public async Task NotifySessionEndedAsync_LinkLocalBackchannelLogoutUri_SkipsUri()
        {
            // Arrange: a link-local URI (the cloud metadata endpoint) registered
            // directly in the database, simulating a row created before
            // registration-time validation existed. The notifier must refuse to
            // make the outbound request (SSRF defense in depth) while still
            // delivering to the valid URI.
            var metadataUri = "http://169.254.169.254/latest/meta-data/";
            var (notifier, handler, _, _) = await CreateNotifierAsync(backchannelLogoutUris: new[] { BackchannelLogoutUri, metadataUri });

            // Act
            await notifier.NotifySessionEndedAsync(SubjectId, SessionId);

            // Assert: only the valid URI received the token.
            var uris = handler.Requests.Select(m => m.Uri).ToArray();
            Assert.Equal(new[] { BackchannelLogoutUri }, uris);
        }

        // ---- Helpers ----

        private static async Task<(BackchannelLogoutNotifier notifier, CapturingHttpMessageHandler handler, FakeTokenSigningAccessor signingAccessor, DbContextOptions<OutbackDbContext> options)> CreateNotifierAsync(string[] backchannelLogoutUris, bool active = true, bool deletedUri = false, string? issuer = Issuer)
        {
            var options = new DbContextOptionsBuilder<OutbackDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

            await using (var context = new OutbackDbContext(options))
            {
                var now = DateTimeOffset.UtcNow;

                var client = new OutbackClient
                {
                    ClientId = ClientId,
                    Active = active,
                    Name = "Backchannel logout client",
                    ClientType = ClientType.Public,
                    Created = now,
                    Updated = now,
                };
                context.Clients.Add(client);

                foreach (var uri in backchannelLogoutUris)
                {
                    context.ClientBackchannelLogoutUris.Add(new OutbackClientBackchannelLogoutUri
                    {
                        Client = client,
                        BackchannelLogoutUri = uri,
                        Created = now,
                        Updated = now,
                        Deleted = deletedUri ? now : null,
                    });
                }

                await context.SaveChangesAsync();
            }

            var sharedContext = new OutbackDbContext(options);
            var handler = new CapturingHttpMessageHandler();
            var signingAccessor = new FakeTokenSigningAccessor();

            var notifier = new BackchannelLogoutNotifier(
                sharedContext,
                signingAccessor,
                new FakeHttpClientFactory(handler),
                new HttpContextAccessor(),
                NullLogger<BackchannelLogoutNotifier>.Instance)
            {
                Issuer = issuer,
            };

            return (notifier, handler, signingAccessor, options);
        }

        /// <summary>
        /// Validates that the token is a well-formed ES256 JWT signed with the
        /// provider's signing key and issued by the expected issuer.
        /// </summary>
        private static async Task ValidateSignatureAsync(string token, FakeTokenSigningAccessor signingAccessor)
        {
            var parameters = new TokenValidationParameters
            {
                ValidIssuer = Issuer,
                ValidateIssuer = true,
                ValidateAudience = false,
                IssuerSigningKey = new ECDsaSecurityKey(signingAccessor.Key),
            };

            var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);

            Assert.True(result.IsValid, result.Exception?.Message ?? "the token signature must be valid");
            Assert.Null(result.Exception);
        }

        /// <summary>
        /// Decodes the JWT header (the first segment) to a <see cref="JsonElement"/>.
        /// </summary>
        private static JsonElement DecodeHeader(string token)
        {
            return DecodeSegment(token.Split('.')[0]);
        }

        /// <summary>
        /// Decodes the JWT payload (the second segment) to a <see cref="JsonElement"/>
        /// so the test can assert on the exact JSON structure of the claims.
        /// </summary>
        private static JsonElement DecodePayload(string token)
        {
            return DecodeSegment(token.Split('.')[1]);
        }

        private static JsonElement DecodeSegment(string segment)
        {
            var base64 = segment.Replace('-', '+').Replace('_', '/');
            switch (base64.Length % 4)
            {
                case 2:
                    base64 += "==";
                    break;
                case 3:
                    base64 += "=";
                    break;
            }

            var bytes = Convert.FromBase64String(base64);
            using var doc = JsonDocument.Parse(bytes);
            return doc.RootElement.Clone();
        }

        /// <summary>
        /// Reads the <c>aud</c> claim, which may be a single string or an array.
        /// </summary>
        private static string GetAudience(JsonElement payload)
        {
            var aud = payload.GetProperty(StandardClaims.Audience);

            if (aud.ValueKind == JsonValueKind.Array)
            {
                return aud.EnumerateArray().Single().GetString()!;
            }

            return aud.GetString()!;
        }

        private static Dictionary<string, string> ParseForm(string body)
        {
            var result = new Dictionary<string, string>();
            foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                result[Uri.UnescapeDataString(kv[0])] = Uri.UnescapeDataString(kv[1]);
            }

            return result;
        }

        /// <summary>
        /// A deterministic ES256 signing key for the notifier and for validating
        /// the produced tokens.
        /// </summary>
        private sealed class FakeTokenSigningAccessor : ITokenSigningAccessor
        {
            public ECDsa Key { get; }

            public FakeTokenSigningAccessor()
            {
                Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            }

            public Task<SecurityKeyWithAlgorithm> GetSigningSecurityKey()
            {
                return Task.FromResult(new SecurityKeyWithAlgorithm(new ECDsaSecurityKey(Key), SecurityAlgorithms.EcdsaSha256));
            }
        }

        private sealed class FakeHttpClientFactory : IHttpClientFactory
        {
            private readonly HttpMessageHandler _handler;

            public FakeHttpClientFactory(HttpMessageHandler handler)
            {
                _handler = handler;
            }

            public HttpClient CreateClient(string name)
            {
                return new HttpClient(_handler);
            }
        }

        /// <summary>
        /// Captures the requests the notifier makes and can simulate transient or
        /// persistent delivery failures.
        /// </summary>
        private sealed class CapturingHttpMessageHandler : HttpMessageHandler
        {
            public List<(string Uri, string Body, string? ContentType)> Requests { get; } = new();

            public int FailFirstN { get; set; }

            public bool AlwaysFail { get; set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
                var contentType = request.Content?.Headers.ContentType?.MediaType;
                Requests.Add((request.RequestUri!.ToString(), body, contentType));

                if (AlwaysFail)
                {
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                }

                if (FailFirstN > 0)
                {
                    FailFirstN--;
                    return new HttpResponseMessage(HttpStatusCode.BadGateway);
                }

                return new HttpResponseMessage(HttpStatusCode.OK);
            }
        }
    }
}

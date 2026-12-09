using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Models;
using Rinsen.Outback.Tests.Helpers;
using SampleServer;
using Xunit;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// STD-001: Pushed Authorization Requests (RFC 9126). The client pushes the
    /// authorization-request parameters to <c>POST /oauth/par</c> (authenticated
    /// with its client credentials); the Authorization Server stores them under a
    /// unique, single-use <c>request_uri</c> with a short lifetime. The authorize
    /// endpoint accepts the <c>request_uri</c> instead of the parameters in the
    /// query string. A <c>request_uri</c> that is unknown, already used, or
    /// expired is an <c>invalid_request_uri</c>.
    /// </summary>
    public class PushedAuthorizationRequestTests
    {
        private const string RequestUriPrefix = "urn:ietf:params:oauth:request_uri:";

        // ---------------------------------------------------------------------
        // PAR endpoint
        // ---------------------------------------------------------------------

        [Fact]
        public async Task PushedAuthorizationRequest_ReturnsSingleUseRequestUri()
        {
            var client = await CreateClientAsync();

            var response = await PushAsync(client, "PKCEWebClientId", new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "scope", "openid" },
                { "code_challenge", ComputeCodeChallenge("test-code-verifier") },
                { "code_challenge_method", "S256" },
                { "redirect_uri", "https://my.domain/signin-oidc" },
            });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var parResponse = await response.Content.ReadFromJsonAsync<PushedAuthorizationRequestResponse>();

            Assert.NotNull(parResponse);
            Assert.StartsWith(RequestUriPrefix, parResponse.RequestUri);
            // RFC 9126 §2.1.1: the lifetime SHOULD be ≤ 60 seconds.
            Assert.Equal(60, parResponse.ExpiresIn);
        }

        [Fact]
        public async Task PushedAuthorizationRequest_WithoutClientCredentials_ReturnsInvalidClient()
        {
            var client = await CreateClientAsync();

            // No client_id / client_secret (and no basic-auth header): the client
            // cannot be authenticated, so the request is rejected.
            var response = await client.PostAsync("oauth/par", new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("response_type", "code"),
                new KeyValuePair<string, string>("scope", "openid"),
                new KeyValuePair<string, string>("code_challenge", ComputeCodeChallenge("test-code-verifier")),
                new KeyValuePair<string, string>("code_challenge_method", "S256"),
                new KeyValuePair<string, string>("redirect_uri", "https://my.domain/signin-oidc"),
            }));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_client", await ReadErrorAsync(response));
        }

        [Fact]
        public async Task PushedAuthorizationRequest_WithWrongClientSecret_ReturnsInvalidClient()
        {
            var client = await CreateClientAsync();

            var response = await PushAsync(client, "PKCEWebClientId", new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "scope", "openid" },
                { "code_challenge", ComputeCodeChallenge("test-code-verifier") },
                { "code_challenge_method", "S256" },
                { "redirect_uri", "https://my.domain/signin-oidc" },
            }, clientSecret: "wrong-secret");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_client", await ReadErrorAsync(response));
        }

        [Fact]
        public async Task PushedAuthorizationRequest_WithoutCodeChallenge_ReturnsInvalidRequest()
        {
            var client = await CreateClientAsync();

            var response = await PushAsync(client, "PKCEWebClientId", new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "scope", "openid" },
                { "redirect_uri", "https://my.domain/signin-oidc" },
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_request", await ReadErrorAsync(response));
        }

        [Fact]
        public async Task PushedAuthorizationRequest_WithUnsupportedResponseType_ReturnsInvalidRequest()
        {
            var client = await CreateClientAsync();

            var response = await PushAsync(client, "PKCEWebClientId", new Dictionary<string, string>
            {
                { "response_type", "token" },
                { "scope", "openid" },
                { "code_challenge", ComputeCodeChallenge("test-code-verifier") },
                { "code_challenge_method", "S256" },
                { "redirect_uri", "https://my.domain/signin-oidc" },
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_request", await ReadErrorAsync(response));
        }

        [Fact]
        public async Task PushedAuthorizationRequest_WithInvalidScope_ReturnsInvalidScope()
        {
            var client = await CreateClientAsync();

            var response = await PushAsync(client, "PKCEWebClientId", new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "scope", "not-a-scope" },
                { "code_challenge", ComputeCodeChallenge("test-code-verifier") },
                { "code_challenge_method", "S256" },
                { "redirect_uri", "https://my.domain/signin-oidc" },
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_scope", await ReadErrorAsync(response));
        }

        [Fact]
        public async Task PushedAuthorizationRequest_WithInvalidRedirectUri_ReturnsInvalidRequest()
        {
            var client = await CreateClientAsync();

            var response = await PushAsync(client, "PKCEWebClientId", new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "scope", "openid" },
                { "code_challenge", ComputeCodeChallenge("test-code-verifier") },
                { "code_challenge_method", "S256" },
                { "redirect_uri", "https://evil.example.com/callback" },
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_request", await ReadErrorAsync(response));
        }

        // ---------------------------------------------------------------------
        // Authorize endpoint via request_uri
        // ---------------------------------------------------------------------

        [Fact]
        public async Task Authorize_ViaRequestUri_ReturnsCode_AndCompletesTokenExchange()
        {
            // Arrange
            var client = await CreateClientAsync();
            var codeVerifier = "abcdefghijklmnopqrstuvqyzABCDEFGHIJKLMNOPQRSTUVWXYZ-._~0123456789";
            var codeChallenge = ComputeCodeChallenge(codeVerifier);

            // Act 1: push the authorization request (the parameters are NOT in the
            // authorize query string — only client_id and request_uri are).
            var parResponse = await PushAsync(client, "PKCEWebClientId", new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "scope", "openid" },
                { "code_challenge", codeChallenge },
                { "code_challenge_method", "S256" },
                { "redirect_uri", "https://my.domain/signin-oidc" },
                { "state", "par-state" },
            });

            var requestUri = (await parResponse.Content.ReadFromJsonAsync<PushedAuthorizationRequestResponse>()).RequestUri;

            // Act 2: authorize with the request_uri only.
            var authorizeUri = "oauth/authorize?client_id=PKCEWebClientId";
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "request_uri", requestUri);

            var authorizeResponse = await client.GetAsync(authorizeUri);

            // Assert: the code is redirected to the stored redirect_uri, and the
            // stored state is echoed back (proof the parameters came from the
            // stored PAR request, not the query string).
            Assert.Equal(HttpStatusCode.Redirect, authorizeResponse.StatusCode);

            var location = authorizeResponse.Headers.Location;
            Assert.NotNull(location);
            Assert.Equal("my.domain", location.Host);
            Assert.Equal("/signin-oidc", location.AbsolutePath);

            var queryParameters = QueryHelpers.ParseQuery(location.Query);
            Assert.True(queryParameters.ContainsKey("code"));
            Assert.Equal("par-state", queryParameters["state"][0]);

            var code = queryParameters["code"][0];

            // Act 3: exchange the code (the PKCE code_verifier proves the code
            // challenge was the one pushed in the PAR request).
            var tokenResponse = await GetTokenResponse(client, "PKCEWebClientId", codeVerifier, code, "https://my.domain/signin-oidc");

            // Assert
            Assert.NotNull(tokenResponse);
            Assert.False(string.IsNullOrEmpty(tokenResponse.AccessToken));
        }

        [Fact]
        public async Task Authorize_SecondUseOfRequestUri_ReturnsInvalidRequestUri()
        {
            // Arrange: a request_uri is single-use (RFC 9126 §2.1.1).
            var client = await CreateClientAsync();

            var parResponse = await PushAsync(client, "PKCEWebClientId", CreateParParameters());
            var requestUri = (await parResponse.Content.ReadFromJsonAsync<PushedAuthorizationRequestResponse>()).RequestUri;

            var authorizeUri = "oauth/authorize?client_id=PKCEWebClientId";
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "request_uri", requestUri);

            // Act 1: the first use is honored (the user is auto-authenticated by
            // the test scheme and the client does not require consent).
            var firstResponse = await client.GetAsync(authorizeUri);

            Assert.Equal(HttpStatusCode.Redirect, firstResponse.StatusCode);

            // Act 2: the second use of the same request_uri is rejected.
            var secondResponse = await client.GetAsync(authorizeUri);

            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, secondResponse.StatusCode);
            Assert.Equal("invalid_request_uri", await ReadErrorAsync(secondResponse));
        }

        [Fact]
        public async Task Authorize_UnknownRequestUri_ReturnsInvalidRequestUri()
        {
            var client = await CreateClientAsync();

            var authorizeUri = "oauth/authorize?client_id=PKCEWebClientId";
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "request_uri", RequestUriPrefix + "00000000000000000000000000000000");

            var response = await client.GetAsync(authorizeUri);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_request_uri", await ReadErrorAsync(response));
        }

        [Fact]
        public async Task Authorize_RequestUriPushedByAnotherClient_ReturnsInvalidRequestUri()
        {
            // Arrange: the client_id in the authorization request MUST match the
            // client that pushed the request (RFC 9126 §2.2).
            var client = await CreateClientAsync();

            var parResponse = await PushAsync(client, "PKCEWebClientId", CreateParParameters());
            var requestUri = (await parResponse.Content.ReadFromJsonAsync<PushedAuthorizationRequestResponse>()).RequestUri;

            // Act: present the request_uri under a different client_id.
            var authorizeUri = "oauth/authorize?client_id=DeviceAuthorizationClientId";
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "request_uri", requestUri);

            var response = await client.GetAsync(authorizeUri);

            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_request_uri", await ReadErrorAsync(response));
        }

        [Fact]
        public async Task Authorize_ClientRequiresPar_DirectRequest_ReturnsInvalidRequest()
        {
            // Arrange: a client with require_pushed_authorization_requests=true
            // MUST NOT be authorized with parameters in the query string.
            var client = await CreateClientAsync();

            var authorizeUri = "oauth/authorize";
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "client_id", "ParRequiredClientId");
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "response_type", "code");
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "scope", "openid");
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "code_challenge", ComputeCodeChallenge("test-code-verifier"));
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "code_challenge_method", "S256");
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "redirect_uri", "https://my.domain/signin-oidc");

            // Act
            var response = await client.GetAsync(authorizeUri);

            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("invalid_request", await ReadErrorAsync(response));
        }

        [Fact]
        public async Task Authorize_ClientRequiresPar_ViaRequestUri_ReturnsCode()
        {
            // Arrange: the same client is authorized when it presents a
            // request_uri obtained from the PAR endpoint.
            var client = await CreateClientAsync();
            var codeVerifier = "abcdefghijklmnopqrstuvqyzABCDEFGHIJKLMNOPQRSTUVWXYZ-._~0123456789";
            var codeChallenge = ComputeCodeChallenge(codeVerifier);

            var parResponse = await PushAsync(client, "ParRequiredClientId", new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "scope", "openid" },
                { "code_challenge", codeChallenge },
                { "code_challenge_method", "S256" },
                { "redirect_uri", "https://my.domain/signin-oidc" },
            });

            var requestUri = (await parResponse.Content.ReadFromJsonAsync<PushedAuthorizationRequestResponse>()).RequestUri;

            // Act
            var authorizeUri = "oauth/authorize?client_id=ParRequiredClientId";
            authorizeUri = QueryHelpers.AddQueryString(authorizeUri, "request_uri", requestUri);

            var authorizeResponse = await client.GetAsync(authorizeUri);

            // Assert
            Assert.Equal(HttpStatusCode.Redirect, authorizeResponse.StatusCode);

            var location = authorizeResponse.Headers.Location;
            Assert.NotNull(location);
            var queryParameters = QueryHelpers.ParseQuery(location.Query);
            Assert.True(queryParameters.ContainsKey("code"));

            var tokenResponse = await GetTokenResponse(client, "ParRequiredClientId", codeVerifier, queryParameters["code"][0], "https://my.domain/signin-oidc");
            Assert.NotNull(tokenResponse);
            Assert.False(string.IsNullOrEmpty(tokenResponse.AccessToken));
        }

        // ---------------------------------------------------------------------
        // In-memory store (single-use and expiry semantics)
        // ---------------------------------------------------------------------

        [Fact]
        public async Task Store_Consume_ReturnsRequest_WhenValid()
        {
            var store = new InMemoryPushedAuthorizationRequestStore();
            var request = CreateStoredRequest();
            request.Expires = DateTimeOffset.UtcNow.AddSeconds(60);

            await store.SaveAsync(request);

            var consumed = await store.ConsumeAsync(request.RequestUri);

            Assert.NotNull(consumed);
            Assert.Equal(request.RequestUri, consumed.RequestUri);
            Assert.Equal(request.ClientId, consumed.ClientId);
            Assert.NotNull(consumed.Used);
        }

        [Fact]
        public async Task Store_Consume_ReturnsNull_OnSecondUse()
        {
            var store = new InMemoryPushedAuthorizationRequestStore();
            var request = CreateStoredRequest();
            request.Expires = DateTimeOffset.UtcNow.AddSeconds(60);

            await store.SaveAsync(request);

            var first = await store.ConsumeAsync(request.RequestUri);
            var second = await store.ConsumeAsync(request.RequestUri);

            Assert.NotNull(first);
            Assert.Null(second);
        }

        [Fact]
        public async Task Store_Consume_ReturnsNull_WhenExpired()
        {
            var store = new InMemoryPushedAuthorizationRequestStore();
            var request = CreateStoredRequest();
            request.Expires = DateTimeOffset.UtcNow.AddSeconds(-1);

            await store.SaveAsync(request);

            var consumed = await store.ConsumeAsync(request.RequestUri);

            Assert.Null(consumed);
        }

        [Fact]
        public async Task Store_Consume_ReturnsNull_ForUnknownRequestUri()
        {
            var store = new InMemoryPushedAuthorizationRequestStore();

            var consumed = await store.ConsumeAsync(RequestUriPrefix + "00000000000000000000000000000000");

            Assert.Null(consumed);
        }

        // ---------------------------------------------------------------------
        // Helpers
        // ---------------------------------------------------------------------

        private static PushedAuthorizationRequest CreateStoredRequest()
        {
            return new PushedAuthorizationRequest
            {
                RequestUri = RequestUriPrefix + Guid.NewGuid().ToString("N"),
                ClientId = "PKCEWebClientId",
                Parameters = new AuthorizeModel
                {
                    ClientId = "PKCEWebClientId",
                    ResponseType = "code",
                    Scope = "openid",
                    RedirectUri = "https://my.domain/signin-oidc",
                    CodeChallenge = ComputeCodeChallenge("test-code-verifier"),
                    CodeChallengeMethod = "S256",
                },
                Created = DateTimeOffset.UtcNow,
            };
        }

        private static Dictionary<string, string> CreateParParameters()
        {
            return new Dictionary<string, string>
            {
                { "response_type", "code" },
                { "scope", "openid" },
                { "code_challenge", ComputeCodeChallenge("test-code-verifier") },
                { "code_challenge_method", "S256" },
                { "redirect_uri", "https://my.domain/signin-oidc" },
            };
        }

        private static async Task<HttpResponseMessage> PushAsync(HttpClient client, string clientId, Dictionary<string, string> parameters, string clientSecret = "pwd")
        {
            var pairs = new List<KeyValuePair<string, string>>(parameters);

            // client_secret_post authentication (the same method as the token
            // endpoint tests).
            pairs.Add(new KeyValuePair<string, string>("client_id", clientId));
            pairs.Add(new KeyValuePair<string, string>("client_secret", clientSecret));

            return await client.PostAsync("oauth/par", new FormUrlEncodedContent(pairs));
        }

        private static async Task<AccessTokenResponse> GetTokenResponse(HttpClient client, string clientId, string codeVerifier, string code, string redirectUri = null)
        {
            var encodedClientIdAndSecret = Base64UrlEncoder.Encode($"{clientId}:pwd");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", encodedClientIdAndSecret);

            var pairs = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("grant_type", "authorization_code"),
                new KeyValuePair<string, string>("code", code),
                new KeyValuePair<string, string>("code_verifier", codeVerifier),
            };

            // RFC 6749 §4.1.3: when redirect_uri was part of the authorization
            // request (it was, in the pushed parameters), it MUST be sent again
            // and its value MUST be identical.
            if (!string.IsNullOrEmpty(redirectUri))
            {
                pairs.Add(new KeyValuePair<string, string>("redirect_uri", redirectUri));
            }

            var tokenResponse = await client.PostAsync("oauth/token", new FormUrlEncodedContent(pairs));
            tokenResponse.EnsureSuccessStatusCode();

            return await tokenResponse.Content.ReadFromJsonAsync<AccessTokenResponse>();
        }

        private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
        {
            var errorResponse = await response.Content.ReadFromJsonAsync<ErrorResponseModel>();

            return errorResponse?.Error ?? string.Empty;
        }

        private static string ComputeCodeChallenge(string codeVerifier)
        {
            var challengeBytes = SHA256.HashData(Encoding.UTF8.GetBytes(codeVerifier));

            return WebEncoders.Base64UrlEncode(challengeBytes);
        }

        private static async Task<HttpClient> CreateClientAsync()
        {
            var application = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                {
                    builder.ConfigureServices(services =>
                    {
                        services.AddAuthentication("Test")
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", options => { });
                    });
                });

            return application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        }

        private class AccessTokenResponse
        {
            [JsonPropertyName("access_token")]
            public string AccessToken { get; set; } = string.Empty;
        }

        private class ErrorResponseModel
        {
            [JsonPropertyName("error")]
            public string Error { get; set; } = string.Empty;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Rinsen.Outback.Tests.Helpers;
using SampleServer;
using Xunit;

namespace Rinsen.Outback.Tests
{
    public class WellKnownEndpoint
    {
        [Fact]
        public async Task MustReturnInformationThatMakesSense()
        {
            // Arrange
            var client = await CreateClientAsync();

            // Act
            var openIdConfigurationModel = await client.GetOpenIdConfiguration();


            Assert.NotNull(openIdConfigurationModel);
            // the default test client speaks http, so the issuer must match the request scheme
            Assert.Equal("http://localhost", openIdConfigurationModel?.Issuer);
            
        }

        [Fact]
        public async Task Issuer_MatchesRequestScheme_OverHttp()
        {
            var client = await CreateClientAsync(new Uri("http://localhost"));

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            Assert.Equal("http://localhost", openIdConfigurationModel.Issuer);
        }

        [Fact]
        public async Task Issuer_MatchesRequestScheme_OverHttps()
        {
            var client = await CreateClientAsync(new Uri("https://localhost"));

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            Assert.Equal("https://localhost", openIdConfigurationModel.Issuer);
        }

        [Fact]
        public async Task DiscoveryUrls_UseTheSchemeOfTheRequest()
        {
            foreach (var scheme in new[] { "http", "https" })
            {
                var client = await CreateClientAsync(new Uri($"{scheme}://localhost"));

                var openIdConfigurationModel = await client.GetOpenIdConfiguration();

                var baseUrl = $"{scheme}://localhost";

                Assert.Equal(baseUrl, openIdConfigurationModel.Issuer);
                Assert.StartsWith(baseUrl, openIdConfigurationModel.JwksUri);
                Assert.StartsWith(baseUrl, openIdConfigurationModel.AuthorizationEndpoint);
                Assert.StartsWith(baseUrl, openIdConfigurationModel.TokenEndpoint);
                Assert.StartsWith(baseUrl, openIdConfigurationModel.UserInfoEndpoint);
                Assert.StartsWith(baseUrl, openIdConfigurationModel.DeviceAuthorizationEndpoint);
            }
        }

        [Fact]
        public async Task EndSessionEndpoint_IsAdvertised()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            Assert.Equal("http://localhost/oauth/logout", openIdConfigurationModel.EndSessionEndpoint);
            Assert.True(openIdConfigurationModel.FrontchannelLogoutSupported);
        }

        [Fact]
        public async Task BackchannelLogout_IsAdvertised()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            // OIDC-011: back-channel logout (OIDC Back-Channel Logout 1.0) must be
            // advertised, and the session must be supported because the logout_token
            // carries the sid claim.
            Assert.True(openIdConfigurationModel.BackchannelLogoutSupported);
            Assert.True(openIdConfigurationModel.BackchannelLogoutSessionSupported);
        }

        [Fact]
        public async Task RevocationEndpoint_IsAdvertised()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            // OIDC-010: the revocation endpoint (RFC 7009) and its auth methods
            // must be advertised in the discovery document.
            Assert.Equal("http://localhost/oauth/revoke", openIdConfigurationModel.RevocationEndpoint);
            Assert.Contains("client_secret_basic", openIdConfigurationModel.RevocationEndpointAuthMethodsSupported);
            Assert.Contains("client_secret_post", openIdConfigurationModel.RevocationEndpointAuthMethodsSupported);
        }

        [Fact]
        public async Task PushedAuthorizationRequestEndpoint_IsAdvertised()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            // STD-001: the PAR endpoint (RFC 9126) is advertised. The server does
            // not globally require PAR (per-client enforcement is a separate
            // setting), so require_pushed_authorization_requests is false.
            Assert.Equal("http://localhost/oauth/par", openIdConfigurationModel.PushedAuthorizationRequestEndpoint);
            Assert.False(openIdConfigurationModel.RequirePushedAuthorizationRequests);
        }

        [Fact]
        public async Task PromptValuesSupported_IsAdvertised()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            Assert.Equal(
                new List<string> { "none", "login", "consent", "select_account" },
                openIdConfigurationModel.PromptValuesSupported);
        }

        [Fact]
        public async Task ResponseTypesSupported_ContainsCode()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            Assert.Equal(new List<string> { "code" }, openIdConfigurationModel.ResponseTypesSupported);
        }

        [Fact]
        public async Task IdTokenSigningAlgValuesSupported_ContainsEs256()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            Assert.Equal(new List<string> { "ES256" }, openIdConfigurationModel.IdTokenSigningAlgValuesSupported);
        }

        [Fact]
        public async Task UserInfoEndpoint_IsPresentAndReachable()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            Assert.False(string.IsNullOrEmpty(openIdConfigurationModel.UserInfoEndpoint));

            // unauthenticated, so the endpoint must answer (401) rather than be missing (404)
            var response = await client.GetAsync("oauth/userinfo");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task SubjectTypesSupported_ContainsPublic()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            Assert.Contains("public", openIdConfigurationModel.SubjectTypesSupported);
        }

        [Fact]
        public async Task GrantTypesSupported_ContainsNoDuplicates()
        {
            var client = await CreateClientAsync();

            var openIdConfigurationModel = await client.GetOpenIdConfiguration();

            Assert.Contains("authorization_code", openIdConfigurationModel.GrantTypesSupported);
            Assert.Equal(openIdConfigurationModel.GrantTypesSupported.Distinct().Count(), openIdConfigurationModel.GrantTypesSupported.Count());
        }

        private static async Task<HttpClient> CreateClientAsync(Uri baseAddress = null)
        {
            var application = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                {
                    // ... Configure test services
                });

            if (baseAddress == null)
            {
                return application.CreateClient();
            }

            return application.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = baseAddress });
        }
    }
}

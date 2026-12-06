using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Rinsen.IdentityProvider.Outback;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Claims;
using Rinsen.Outback.Controllers;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Models;
using Rinsen.Outback.Tests.Helpers;
using Xunit;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-002: RP-initiated logout (the <c>end_session_endpoint</c>). The session
    /// is always ended (the authentication cookie is signed out); a
    /// <c>post_logout_redirect_uri</c> is only honored when it is registered for a
    /// client and is an absolute http(s) URI, with the <c>state</c> echoed back.
    /// An unregistered or unsafe URI is never honored (no open redirect).
    /// </summary>
    public class OAuthLogoutTests
    {
        private const string ClientId = "LogoutWebClientId";
        private const string PostLogoutRedirectUri = "https://my.domain/signout";
        private const string State = "test-state";

        [Fact]
        public async Task Logout_RegisteredPostLogoutRedirectUri_RedirectsWithStateAndEndsSession()
        {
            // Arrange
            var (controller, authService, _) = await CreateControllerAsync(PostLogoutRedirectUri);

            // Act
            var result = await controller.Logout(new LogoutModel
            {
                PostLogoutRedirectUri = PostLogoutRedirectUri,
                State = State,
            });

            // Assert: redirected back to the registered URI with the state echoed
            var redirect = Assert.IsType<RedirectResult>(result);
            Assert.StartsWith(PostLogoutRedirectUri, redirect.Url);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal(State, query["state"]);

            // ... and the session was ended via the cookie scheme
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
        }

        [Fact]
        public async Task Logout_UnregisteredPostLogoutRedirectUri_DoesNotRedirectButEndsSession()
        {
            // Arrange: the client registered a different post-logout redirect URI
            var (controller, authService, _) = await CreateControllerAsync(PostLogoutRedirectUri);

            // Act: the caller asks to be redirected to an unregistered URI
            var result = await controller.Logout(new LogoutModel
            {
                PostLogoutRedirectUri = "https://evil.example/steal",
            });

            // Assert: not redirected (no open redirect), but the session is still ended
            Assert.IsNotType<RedirectResult>(result);
            Assert.IsType<ContentResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
        }

        [Fact]
        public async Task Logout_NonHttpScheme_DoesNotRedirectEvenIfRegistered()
        {
            // Arrange: even a registered non-http(s) URI must not be honored
            var (controller, authService, _) = await CreateControllerAsync("javascript:alert(1)");

            // Act
            var result = await controller.Logout(new LogoutModel
            {
                PostLogoutRedirectUri = "javascript:alert(1)",
            });

            // Assert: refused (only absolute http(s) URIs are acceptable), session still ended
            Assert.IsNotType<RedirectResult>(result);
            Assert.IsType<ContentResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
        }

        [Fact]
        public async Task Logout_NoPostLogoutRedirectUri_ReturnsContentAndEndsSession()
        {
            // Arrange
            var (controller, authService, _) = await CreateControllerAsync(PostLogoutRedirectUri);

            // Act
            var result = await controller.Logout(new LogoutModel());

            // Assert: a plain sign-out confirmation, and the session was ended
            var content = Assert.IsType<ContentResult>(result);
            Assert.Equal("You have been signed out.", content.Content);
            Assert.Equal("text/plain", content.ContentType);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
        }

        [Fact]
        public async Task Logout_PostFormBody_RedirectsWithStateAndEndsSession()
        {
            // Arrange
            var (controller, authService, _) = await CreateControllerAsync(PostLogoutRedirectUri);

            // The parameters arrive in the form body instead of the query string.
            var request = controller.ControllerContext.HttpContext.Request;
            request.ContentType = "application/x-www-form-urlencoded";
            request.Form = new FormCollection(new Dictionary<string, StringValues>
            {
                { "post_logout_redirect_uri", PostLogoutRedirectUri },
                { "state", State },
            });

            // Act: the query-bound model is empty; the values come from the form body
            var result = await controller.Logout(new LogoutModel());

            // Assert: redirected with the state echoed, and the session was ended
            var redirect = Assert.IsType<RedirectResult>(result);
            Assert.StartsWith(PostLogoutRedirectUri, redirect.Url);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal(State, query["state"]);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
        }

        [Fact]
        public async Task Logout_AuthenticatedUser_TriggersBackchannelLogoutNotifier()
        {
            // Arrange: a registered notifier and an authenticated user with sub and sid
            var notifier = new CapturingBackchannelLogoutNotifier();
            const string subjectId = "11111111-2222-3333-4444-555555555555";
            const string sessionId = "a-session-id";
            var (controller, authService, _) = await CreateControllerAsync(PostLogoutRedirectUri, notifier);

            var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(StandardClaims.Subject, subjectId, ClaimValueTypes.String),
                new Claim(StandardClaims.SessionId, sessionId, ClaimValueTypes.String),
            }, CookieAuthenticationDefaults.AuthenticationScheme));
            controller.ControllerContext.HttpContext.User = user;

            // Act
            var result = await controller.Logout(new LogoutModel());

            // Assert: the session was still ended, and the notifier was called with the
            // subject and session id read from the principal.
            Assert.IsType<ContentResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);

            var call = Assert.Single(notifier.Calls);
            Assert.Equal(subjectId, call.SubjectId);
            Assert.Equal(sessionId, call.SessionId);
        }

        [Fact]
        public async Task Logout_NotAuthenticated_DoesNotTriggerBackchannelLogoutNotifier()
        {
            // Arrange: a registered notifier but no authenticated user
            var notifier = new CapturingBackchannelLogoutNotifier();
            var (controller, authService, _) = await CreateControllerAsync(PostLogoutRedirectUri, notifier);

            // Act
            var result = await controller.Logout(new LogoutModel());

            // Assert: the session is ended, but the notifier is not called (no subject)
            Assert.IsType<ContentResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
            Assert.Empty(notifier.Calls);
        }

        private static async Task<(OAuthController, FakeAuthenticationService, DbContextOptions<OutbackDbContext>)> CreateControllerAsync(string? postLogoutRedirectUri, IBackchannelLogoutNotifier? backchannelLogoutNotifier = null)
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
                    Active = true,
                    Name = "Logout web client",
                    ClientType = ClientType.Public,
                    Created = now,
                    Updated = now,
                };

                context.Clients.Add(client);
                await context.SaveChangesAsync();

                if (postLogoutRedirectUri is not null)
                {
                    context.ClientPostLogoutRedirectUris.Add(new OutbackClientPostLogoutRedirectUri
                    {
                        Client = client,
                        PostLogoutRedirectUri = postLogoutRedirectUri,
                        Created = now,
                        Updated = now,
                    });

                    await context.SaveChangesAsync();
                }
            }

            // One shared DbContext instance backs the accessor (InMemory), mirroring how
            // the app resolves scoped accessors against the same context.
            var sharedContext = new OutbackDbContext(options);

            var clientAccessor = new ClientAccessor(sharedContext);
            var clientService = new Rinsen.Outback.Clients.ClientService(clientAccessor, NullLogger<Rinsen.Outback.Clients.ClientService>.Instance);

            var authService = new FakeAuthenticationService();

            var services = new ServiceCollection();
            services.AddSingleton<IAuthenticationService>(authService);
            if (backchannelLogoutNotifier is not null)
            {
                services.AddSingleton(backchannelLogoutNotifier);
            }
            var serviceProvider = services.BuildServiceProvider();

            var controller = new OAuthController(
                clientService,
                new IGrantTypeHandler[0],
                NullLogger<OAuthController>.Instance,
                new FakeUserInfoAccessor(),
                new FakeGrantAccessor(null))
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        RequestServices = serviceProvider,
                    },
                },
            };

            return (controller, authService, options);
        }

        private sealed class FakeAuthenticationService : IAuthenticationService
        {
            public List<string> SignOutSchemes { get; } = new List<string>();

            public Task<AuthenticateResult> AuthenticateAsync(HttpContext httpContext, string? scheme)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            public Task SignInAsync(HttpContext httpContext, string? scheme, ClaimsPrincipal user, AuthenticationProperties? properties)
            {
                return Task.CompletedTask;
            }

            public Task ChallengeAsync(HttpContext httpContext, string? scheme, AuthenticationProperties? properties)
            {
                return Task.CompletedTask;
            }

            public Task ForbidAsync(HttpContext httpContext, string? scheme, AuthenticationProperties? properties)
            {
                return Task.CompletedTask;
            }

            public Task SignOutAsync(HttpContext httpContext, string? scheme, AuthenticationProperties? properties)
            {
                SignOutSchemes.Add(scheme ?? string.Empty);
                return Task.CompletedTask;
            }
        }

        private sealed class FakeUserInfoAccessor : IUserInfoAccessor
        {
            public Task<Dictionary<string, string>> GetUserInfoClaims(string subjectId, IEnumerable<string> scopes)
            {
                return Task.FromResult(new Dictionary<string, string>());
            }
        }

        /// <summary>
        /// Captures the <see cref="IBackchannelLogoutNotifier.NotifySessionEndedAsync"/>
        /// calls so a test can assert the logout triggered a back-channel logout.
        /// </summary>
        private sealed class CapturingBackchannelLogoutNotifier : IBackchannelLogoutNotifier
        {
            public List<(string SubjectId, string? SessionId)> Calls { get; } = new();

            public Task NotifySessionEndedAsync(string subjectId, string? sessionId, CancellationToken cancellationToken = default)
            {
                Calls.Add((subjectId, sessionId));
                return Task.CompletedTask;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Rinsen.IdentityProvider.Outback;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback.Claims;
using Xunit;

namespace Rinsen.IdentityProvider.Tests
{
    /// <summary>
    /// DEF-001: the userinfo / ID-token claim path must not inject any
    /// debug/test claims. <see cref="UserInfoAccessor"/> previously added a
    /// hardcoded <c>fredde_test</c> claim to every result; this test pins the
    /// behavior: only the standard user-info claims configured on the scope
    /// are returned, and no stray debug keys are present.
    /// </summary>
    public class UserInfoAccessorTests
    {
        private static readonly Guid SubjectId = Guid.NewGuid();

        [Fact]
        public async Task GetUserInfoClaims_ReturnsConfiguredStandardClaims()
        {
            // Arrange: an "email" scope with the standard user-info claims,
            // and an identity with known values
            var options = CreateOptions();

            await using (var context = new OutbackDbContext(options))
            {
                var now = DateTimeOffset.UtcNow;
                var scope = new OutbackScope
                {
                    DisplayName = "Email",
                    ScopeName = "email",
                    Audience = "https://api.example.com",
                    Enabled = true,
                    ClaimsInIdToken = true,
                    Created = now,
                    Updated = now,
                };

                foreach (var claimType in new[]
                {
                    StandardClaims.Name,
                    StandardClaims.GivenName,
                    StandardClaims.FamilyName,
                    StandardClaims.Email,
                    StandardClaims.EmailVerified,
                    StandardClaims.PhoneNumber,
                    StandardClaims.PhoneNumberVerified,
                })
                {
                    scope.ScopeClaims.Add(new OutbackScopeClaim
                    {
                        Type = claimType,
                        Description = claimType,
                        Created = now,
                        Updated = now,
                    });
                }

                context.Scopes.Add(scope);
                await context.SaveChangesAsync();
            }

            var accessor = new UserInfoAccessor(new FakeIdentityService(), new OutbackDbContext(options));

            // Act
            var claims = await accessor.GetUserInfoClaims(SubjectId.ToString(), new[] { "email" });

            // Assert: the configured standard claims are present with the
            // expected values (positive control — proves the fixture works)
            Assert.Equal("Jane Doe", claims[StandardClaims.Name]);
            Assert.Equal("Jane", claims[StandardClaims.GivenName]);
            Assert.Equal("Doe", claims[StandardClaims.FamilyName]);
            Assert.Equal("jane@example.com", claims[StandardClaims.Email]);
            Assert.Equal("true", claims[StandardClaims.EmailVerified]);
            Assert.Equal("+14255551212", claims[StandardClaims.PhoneNumber]);
            Assert.Equal("true", claims[StandardClaims.PhoneNumberVerified]);
        }

        [Fact]
        public async Task GetUserInfoClaims_DoesNotContainDebugClaims()
        {
            // Arrange: a scope with standard claims (same shape as production)
            var options = CreateOptions();

            await using (var context = new OutbackDbContext(options))
            {
                var now = DateTimeOffset.UtcNow;
                var scope = new OutbackScope
                {
                    DisplayName = "Email",
                    ScopeName = "email",
                    Audience = "https://api.example.com",
                    Enabled = true,
                    ClaimsInIdToken = true,
                    Created = now,
                    Updated = now,
                };

                scope.ScopeClaims.Add(new OutbackScopeClaim
                {
                    Type = StandardClaims.Email,
                    Description = "email",
                    Created = now,
                    Updated = now,
                });

                context.Scopes.Add(scope);
                await context.SaveChangesAsync();
            }

            var accessor = new UserInfoAccessor(new FakeIdentityService(), new OutbackDbContext(options));

            // Act
            var claims = await accessor.GetUserInfoClaims(SubjectId.ToString(), new[] { "email" });

            // Assert: the expected claim is present (so the test is not
            // vacuous), and no debug/test claim — in particular the removed
            // `fredde_test` — leaked into the result
            Assert.True(claims.ContainsKey(StandardClaims.Email), "email claim is missing");
            Assert.False(claims.ContainsKey("fredde_test"), "debug claim 'fredde_test' must not be present");

            // Guard against any other stray non-standard claim keys
            var expected = new HashSet<string>
            {
                StandardClaims.Name,
                StandardClaims.GivenName,
                StandardClaims.FamilyName,
                StandardClaims.Email,
                StandardClaims.EmailVerified,
                StandardClaims.PhoneNumber,
                StandardClaims.PhoneNumberVerified,
            };

            var unexpected = claims.Keys.Except(expected).ToArray();
            Assert.Empty(unexpected);
        }

        private static DbContextOptions<OutbackDbContext> CreateOptions()
        {
            return new DbContextOptionsBuilder<OutbackDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
        }

        private sealed class FakeIdentityService : IIdentityService
        {
            public Task<Identity> GetIdentityAsync(Guid identityId)
            {
                return Task.FromResult(CreateIdentity(identityId));
            }

            public Task<Identity> GetIdentityAsync()
            {
                return Task.FromResult(CreateIdentity(Guid.NewGuid()));
            }

            public void UpdateIdentityDetails(string firstName, string lastName, string email, string phoneNumber)
            {
                // Not used by these tests
            }

            public Task<CreateIdentityResult> CreateAsync(string firstName, string lastName, string email, string phoneNumber)
            {
                throw new NotSupportedException("Not used by these tests");
            }

            private static Identity CreateIdentity(Guid identityId)
            {
                return new Identity
                {
                    IdentityId = identityId,
                    GivenName = "Jane",
                    Surname = "Doe",
                    Email = "jane@example.com",
                    EmailConfirmed = true,
                    PhoneNumber = "+14255551212",
                    PhoneNumberConfirmed = true,
                    Created = DateTimeOffset.UtcNow,
                    Updated = DateTimeOffset.UtcNow,
                };
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Claims;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Models;

namespace Rinsen.Outback.JwtTokens;

internal class TokenService : ITokenService
{
    private readonly ITokenSigningAccessor _tokenSigningAccessor;
    private readonly IUserInfoAccessor _userInfoAccessor;
    private readonly IScopeAccessor _scopeAccessor;

    public TokenService(ITokenSigningAccessor tokenSigningAccessor,
        IUserInfoAccessor userInfoAccessor,
        IScopeAccessor scopeAccessor
        )
    {
        _tokenSigningAccessor = tokenSigningAccessor;
        _userInfoAccessor = userInfoAccessor;
        _scopeAccessor = scopeAccessor;
    }

    public Task<AccessTokenResponse> CreateTokenResponseAsync(Client client, AuthorizationCodeGrant persistedGrant, string issuer)
    {
        return CreateTokenResponseAsync(client, persistedGrant, null, issuer);
    }

    public async Task<AccessTokenResponse> CreateTokenResponseAsync(Client client, AuthorizationCodeGrant persistedGrant, string? refreshToken, string issuer)
    {
        var tokenHandler = new JsonWebTokenHandler();
        var key = await _tokenSigningAccessor.GetSigningSecurityKey();
        var accessTokenString = await CreateAccessToken(client, persistedGrant.Scope, persistedGrant.SubjectId, issuer, tokenHandler, key);

        if (client.IssueRefreshToken && client.IssueIdentityToken)
        {
            var identityTokenString = await CreateIdentityToken(client, persistedGrant.SubjectId, persistedGrant.Nonce, persistedGrant.Scope, persistedGrant.AuthTime, persistedGrant.Amr, persistedGrant.Acr, persistedGrant.SessionId, persistedGrant.Claims, accessTokenString, issuer, tokenHandler, key);

            if (string.IsNullOrEmpty(refreshToken))
            {
                throw new Exception($"No refresh token defined for client {client.ClientId}");
            }

            return new AccessTokenResponse
            {
                AccessToken = accessTokenString,
                ExpiresIn = client.AccessTokenLifetime,
                RefreshToken = refreshToken,
                IdentityToken = identityTokenString,
                TokenType = "Bearer"
            };
        }
        else if (client.IssueIdentityToken)
        {
            var identityTokenString = await CreateIdentityToken(client, persistedGrant.SubjectId, persistedGrant.Nonce, persistedGrant.Scope, persistedGrant.AuthTime, persistedGrant.Amr, persistedGrant.Acr, persistedGrant.SessionId, persistedGrant.Claims, accessTokenString, issuer, tokenHandler, key);

            return new AccessTokenResponse
            {
                AccessToken = accessTokenString,
                ExpiresIn = client.AccessTokenLifetime,
                IdentityToken = identityTokenString,
                TokenType = "Bearer"
            };
        }
        else if (client.IssueRefreshToken)
        {
            if (string.IsNullOrEmpty(refreshToken))
            {
                throw new Exception($"No refresh token defined for client {client.ClientId}");
            }

            return new AccessTokenResponse
            {
                AccessToken = accessTokenString,
                ExpiresIn = client.AccessTokenLifetime,
                RefreshToken = refreshToken,
                TokenType = "Bearer"
            };
        }
        else
        {
            return new AccessTokenResponse
            {
                AccessToken = accessTokenString,
                ExpiresIn = client.AccessTokenLifetime,
                TokenType = "Bearer"
            };
        }
    }

    private async Task<string> CreateAccessToken(Client client, string scope, string subjectId, string issuer, JsonWebTokenHandler tokenHandler, SecurityKeyWithAlgorithm key)
    {
        var audiences = await GetAudience(client);

        var accessTokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = null,
            TokenType = "at+jwt",
            Expires = DateTime.UtcNow.AddSeconds(client.AccessTokenLifetime),
            Issuer = issuer,
            IssuedAt = DateTime.UtcNow,
            SigningCredentials = new SigningCredentials(key.SecurityKey, key.Algorithm),
        };

        accessTokenDescriptor.Claims = new Dictionary<string, object>
            {
                { StandardClaims.ClientIdentifier, client.ClientId },
                { StandardClaims.Scope, scope },
                { StandardClaims.Subject, subjectId }
            };

        if (audiences.Any())
        {
            accessTokenDescriptor.Claims.Add(StandardClaims.Audience, audiences);
        }

        if (client.ClientClaims.Any())
        {
            foreach (var claim in client.ClientClaims)
            {
                accessTokenDescriptor.Claims.Add(claim.Type, claim.Value);
            }
        }

        return tokenHandler.CreateToken(accessTokenDescriptor);
    }

    private async Task<string> CreateIdentityToken(Client client, string subjectId, string? nonce, string scope, DateTimeOffset? authTime, string? amr, string? acr, string? sessionId, string? claims, string? accessToken, string issuer, JsonWebTokenHandler tokenHandler, SecurityKeyWithAlgorithm key)
    {
        // OIDC-009: parse the claims request (OIDC Core §5.5). An empty or
        // missing parameter means no claims were requested, so the ID token
        // includes all available user-info claims (current behavior).
        var claimsRequest = ClaimsRequest.Parse(claims);

        var identityTokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = null,
            TokenType = null,
            Expires = DateTime.UtcNow.AddSeconds(client.IdentityTokenLifetime),
            Issuer = issuer,
            IssuedAt = DateTime.UtcNow,
            Audience = client.ClientId,
            SigningCredentials = new SigningCredentials(key.SecurityKey, key.Algorithm),
        };

        identityTokenDescriptor.Claims = new Dictionary<string, object>
            {
                { StandardClaims.Subject, subjectId }
            };

        if (!string.IsNullOrEmpty(nonce))
        {
            identityTokenDescriptor.Claims.Add(StandardClaims.Nonce, nonce);
        }

        // OIDC-006: at_hash (OIDC Core §2.5) — the base64url encoding of the
        // left-most half of SHA-256 over the ASCII access token, binding the ID
        // token to the access token issued alongside it. Omitted when no access
        // token is present.
        if (!string.IsNullOrEmpty(accessToken))
        {
            identityTokenDescriptor.Claims.Add(StandardClaims.AccessTokenHash, ComputeAtHash(accessToken));
        }

        // OIDC-004: auth_time (OIDC Core §2.5/§3.1.3.4) — the time of the last
        // end-user authentication (Unix seconds), captured at login. Omitted
        // when the session did not record one.
        if (authTime is not null)
        {
            identityTokenDescriptor.Claims.Add(StandardClaims.AuthenticationTime, authTime.Value.ToUnixTimeSeconds());
        }

        // OIDC-005: amr (OIDC Core §2.5, IANA OAuth Authentication Method
        // References) — the authentication methods used in the last end-user
        // authentication (e.g. ["pwd","otp"]), captured at login. Emitted as a
        // JSON array; omitted when the session did not record any method.
        if (!string.IsNullOrWhiteSpace(amr))
        {
            identityTokenDescriptor.Claims.Add(StandardClaims.AuthenticationMethodsReferences, amr.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        // OIDC-008: acr (OIDC Core §2.5) — the Authentication Context Class
        // reached by the last end-user authentication (e.g. "0" = password,
        // "1" = password + 2FA), captured at login. Omitted when the session
        // did not record one.
        if (!string.IsNullOrEmpty(acr))
        {
            identityTokenDescriptor.Claims.Add(StandardClaims.AuthenticationContextClassReference, acr);
        }

        // OIDC-007: sid (OIDC Core §2.5, OIDC Session Management 1.0) — the
        // session identifier, generated at login and stable for the lifetime
        // of the session. Omitted when the session did not record one.
        if (!string.IsNullOrEmpty(sessionId))
        {
            identityTokenDescriptor.Claims.Add(StandardClaims.SessionId, sessionId);
        }

        if (client.AddUserInfoClaimsInIdentityToken)
        {
            var scopes = scope.Split(' ');
            var userInfoClaims = await _userInfoAccessor.GetUserInfoClaims(subjectId, scopes);

            // OIDC-009: when a claims request is present (OIDC Core §5.5), only
            // the requested user-info claims are included in the ID token.
            // Without a claims request, all available claims are included
            // (current behavior).
            var requestedClaims = claimsRequest.IsEmpty ? null : claimsRequest.Claims;

            foreach (var claim in userInfoClaims)
            {
                switch (claim.Key)
                {
                    case StandardClaims.Issuer:
                    case StandardClaims.Subject:
                    case StandardClaims.Audience:
                    case StandardClaims.Expiration:
                    case StandardClaims.IssuedAt:
                    case StandardClaims.AuthenticationTime:
                    case StandardClaims.AuthenticationMethodsReferences:
                    case StandardClaims.Nonce:
                    case StandardClaims.AuthenticationContextClassReference:
                    case StandardClaims.AuthorizedParty:
                    case StandardClaims.AccessTokenHash:
                    case StandardClaims.SessionId:
                        // Ignore OpenId standard claims
                        break;
                    default:
                        if (requestedClaims is not null && !requestedClaims.ContainsKey(claim.Key))
                        {
                            // Not requested in the claims parameter — skip it.
                            continue;
                        }

                        identityTokenDescriptor.Claims.Add(claim.Key, claim.Value);
                        break;
                }
            }
        }

        // OIDC-009: essential claims (OIDC Core §5.5) — a claim marked
        // essential MUST be present in the ID token. When it cannot be
        // satisfied (e.g. it is not available for the granted scopes), throw so
        // the token endpoint can return an invalid_request.
        if (!claimsRequest.IsEmpty)
        {
            // The claims that will be present in the ID token: the ones added
            // to the descriptor above, plus the JWT-standard claims the token
            // handler always adds (sub is already in the descriptor).
            var presentClaims = new HashSet<string>(identityTokenDescriptor.Claims.Keys, StringComparer.Ordinal)
            {
                StandardClaims.Issuer,
                StandardClaims.Audience,
                StandardClaims.Expiration,
                StandardClaims.IssuedAt,
            };

            foreach (var claimName in claimsRequest.Claims.Keys)
            {
                if (claimsRequest.IsEssential(claimName) && !presentClaims.Contains(claimName))
                {
                    throw new EssentialClaimNotSatisfiedException(claimName);
                }
            }
        }

        return tokenHandler.CreateToken(identityTokenDescriptor);
    }

    /// <summary>
    /// OIDC-006: computes the <c>at_hash</c> value — the base64url encoding of
    /// the left-most half of the SHA-256 hash of the ASCII representation of the
    /// access token (OIDC Core §2.5).
    /// </summary>
    private static string ComputeAtHash(string accessToken)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(accessToken));

        return WebEncoders.Base64UrlEncode(hash.AsSpan(0, hash.Length / 2).ToArray());
    }

    public async Task<AccessTokenResponse> CreateTokenResponseAsync(Client client, string issuer)
    {
        var tokenHandler = new JsonWebTokenHandler();
        var key = await _tokenSigningAccessor.GetSigningSecurityKey();

        var audiences = await GetAudience(client);

        var accessTokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new Claim[]
            {
                            new Claim(StandardClaims.Subject, client.ClientId)
            }),
            TokenType = "at+jwt",
            Expires = DateTime.UtcNow.AddSeconds(client.AccessTokenLifetime),
            Issuer = issuer,
            IssuedAt = DateTime.UtcNow,
            Audience = audiences[0],
            SigningCredentials = new SigningCredentials(key.SecurityKey, key.Algorithm),
        };

        accessTokenDescriptor.Claims = new Dictionary<string, object>
            {
                { StandardClaims.ClientIdentifier, client.ClientId },
                { StandardClaims.Scope, string.Join(' ', client.Scopes) }
            };

        if (audiences.Any())
        {
            accessTokenDescriptor.Claims.Add(StandardClaims.Audience, audiences);
        }

        if (client.ClientClaims.Any())
        {
            foreach (var claim in client.ClientClaims)
            {
                accessTokenDescriptor.Claims.Add(claim.Type, claim.Value);
            }
        }

        var accessToken = tokenHandler.CreateToken(accessTokenDescriptor);
        
        return new AccessTokenResponse
        {
            AccessToken = accessToken,
            ExpiresIn = client.AccessTokenLifetime,
            TokenType = "Bearer"
        };
    }

    public async Task<AccessTokenResponse> CreateTokenResponseAsync(Client client, DeviceCodeGrant deviceAuthorizationGrant, string issuer)
    {
        if (string.IsNullOrEmpty(deviceAuthorizationGrant.SubjectId))
        {
            throw new Exception("Subject is required to create a token response");
        }

        var tokenHandler = new JsonWebTokenHandler();
        var key = await _tokenSigningAccessor.GetSigningSecurityKey();

        var accessTokenString = await CreateAccessToken(client, deviceAuthorizationGrant.Scope, deviceAuthorizationGrant.SubjectId, issuer, tokenHandler, key);

        return new AccessTokenResponse
        {
            AccessToken = accessTokenString,
            ExpiresIn = client.AccessTokenLifetime,
            TokenType = "Bearer"
        };
    }

    private async Task<IReadOnlyList<string>> GetAudience(Client client)
    {
        var scopes = await _scopeAccessor.GetScopesAsync(client.Scopes);

        return scopes.Select(m => m.Audience).Distinct().ToList();
    }

    public async Task<AccessTokenResponse> CreateTokenResponseAsync(Client client, RefreshTokenGrant refreshTokenGrant, string refreshToken, string issuer)
    {
        if (!client.IssueRefreshToken)
        {
            throw new Exception($"No support for refresh tokens for client {client.ClientId}");
        }

        if (string.IsNullOrEmpty(refreshToken))
        {
            throw new Exception($"No refresh token defined for client {client.ClientId}");
        }

        var tokenHandler = new JsonWebTokenHandler();
        var key = await _tokenSigningAccessor.GetSigningSecurityKey();
        var accessTokenString = await CreateAccessToken(client, refreshTokenGrant.Scope, refreshTokenGrant.SubjectId, issuer, tokenHandler, key);

        if (client.IssueIdentityToken)
        {
            // OIDC-004: the refresh-token flow has no recorded authentication
            // time, so the ID token omits auth_time.
            // OIDC-005: likewise, no recorded authentication methods, so the
            // ID token omits amr.
            // OIDC-006: the access token is still issued alongside, so at_hash
            // binds the ID token to it.
            // OIDC-007: the session identifier is carried on the refresh grant,
            // so the ID token keeps the same sid across the session.
            // OIDC-008: the refresh flow has no recorded authentication context
            // class, so the ID token omits acr (consistent with auth_time/amr).
            // OIDC-009: the refresh flow has no claims request (it is bound to
            // the authorization request), so the ID token includes all
            // available user-info claims (consistent with auth_time/amr/acr).
            var identityTokenString = await CreateIdentityToken(client, refreshTokenGrant.SubjectId, null, refreshTokenGrant.Scope, null, null, null, refreshTokenGrant.SessionId, null, accessTokenString, issuer, tokenHandler, key);

            return new AccessTokenResponse
            {
                AccessToken = accessTokenString,
                ExpiresIn = client.AccessTokenLifetime,
                RefreshToken = refreshToken,
                IdentityToken = identityTokenString,
                TokenType = "Bearer"
            };
        }

        return new AccessTokenResponse
        {
            AccessToken = accessTokenString,
            ExpiresIn = client.AccessTokenLifetime,
            RefreshToken = refreshToken,
            TokenType = "Bearer"
        };
    }
}

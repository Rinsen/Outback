using System;
using System.Linq;
using System.Security;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Configuration;
using Rinsen.Outback.Helpers;
using Rinsen.Outback.JwtTokens;
using Rinsen.Outback.Models;

namespace Rinsen.Outback.Grants
{
    internal class AuthorizationCodeGrantTypeHandler : IGrantTypeHandler
    {
        private readonly IOutbackConfigurationAccessor _outbackConfigurationAccessor;
        private readonly ITokenService _tokenFactory;
        private readonly ICodeGrantAccessor _codeGrantAccessor;
        private readonly IRefreshTokenGrantTypeHandler _refreshTokenGrantTypeHandler;
        private readonly RandomStringGenerator _randomStringGenerator;
        private readonly ILogger<AuthorizationCodeGrantTypeHandler> _logger;

        public AuthorizationCodeGrantTypeHandler(
            IOutbackConfigurationAccessor outbackConfigurationAccessor,
            ITokenService tokenFactory,
            ICodeGrantAccessor codeGrantAccessor,
            IRefreshTokenGrantTypeHandler refreshTokenGrantTypeHandler,
            RandomStringGenerator randomStringGenerator,
            ILogger<AuthorizationCodeGrantTypeHandler> logger)
        {
            _outbackConfigurationAccessor = outbackConfigurationAccessor;
            _tokenFactory = tokenFactory;
            _codeGrantAccessor = codeGrantAccessor;
            _refreshTokenGrantTypeHandler = refreshTokenGrantTypeHandler;
            _randomStringGenerator = randomStringGenerator;
            _logger = logger;
        }

        public string GrantType => "authorization_code";

        public async Task<TokenResponse> GetTokenAsync(TokenModel tokenModel, Client client, string issuer)
        {
            if (!await _outbackConfigurationAccessor.IsCodeGrantActiveAsync())
            {
                _logger.LogError("Code grant is not active for client {ClientId}", client.ClientId);
                return new TokenResponse { ErrorResponse = new ErrorResponse { Error = ErrorResponses.InvalidGrant } };
            }

            if (string.IsNullOrEmpty(tokenModel.Code))
            {
                _logger.LogError("No code for client {ClientId}", client.ClientId);
                return new TokenResponse { ErrorResponse = new ErrorResponse { Error = ErrorResponses.InvalidRequest } };
            }

            if (string.IsNullOrEmpty(tokenModel.CodeVerifier))
            {
                _logger.LogError("No code verifier for client {ClientId}", client.ClientId);
                return new TokenResponse { ErrorResponse = new ErrorResponse { Error = ErrorResponses.InvalidRequest } };
            }

            if (!AbnfValidationHelper.IsValid(tokenModel.CodeVerifier, 43, 128))
            {
                _logger.LogError("Code verifier is not ABNF valid for client {ClientId}", client.ClientId);
                return new TokenResponse { ErrorResponse = new ErrorResponse { Error = ErrorResponses.InvalidRequest } };
            }

            AuthorizationCodeGrant persistedGrant;
            try
            {
                persistedGrant = await GetCodeGrantAsync(tokenModel.Code, client.ClientId, tokenModel.CodeVerifier);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to resolve grant for client {ClientId}", client.ClientId);
                return new TokenResponse { ErrorResponse = new ErrorResponse { Error = ErrorResponses.InvalidGrant } };
            }

            // Validate return url if provided (same behavior as ConnectController)
            if (!string.Equals(persistedGrant.RedirectUri, tokenModel.RedirectUri))
            {
                _logger.LogError("Redirect uri '{RedirectUri}' did not match granted '{GrantedRedirectUri}' redirect uri", tokenModel.RedirectUri, persistedGrant.RedirectUri);
                return new TokenResponse { ErrorResponse = new ErrorResponse { Error = ErrorResponses.InvalidGrant } };
            }

            AccessTokenResponse accessTokenResponse;
            try
            {
                if (client.IssueRefreshToken)
                {
                    var refreshToken = await _refreshTokenGrantTypeHandler.CreateNewRefreshTokenAsync(client, persistedGrant.Scope, persistedGrant.SubjectId, persistedGrant.FamilyId, persistedGrant.SessionId);

                    accessTokenResponse = await _tokenFactory.CreateTokenResponseAsync(client, persistedGrant, refreshToken, issuer);
                }
                else
                {
                    accessTokenResponse = await _tokenFactory.CreateTokenResponseAsync(client, persistedGrant, issuer);
                }
            }
            catch (EssentialClaimNotSatisfiedException e)
            {
                // OIDC-009: an essential claim (OIDC Core §5.5) could not be
                // satisfied for the granted scopes — the token endpoint returns
                // an invalid_request.
                _logger.LogWarning("Essential claim {ClaimName} could not be satisfied for client {ClientId}", e.ClaimName, client.ClientId);

                return new TokenResponse { ErrorResponse = new ErrorResponse { Error = ErrorResponses.InvalidRequest } };
            }

            return new TokenResponse { AccessTokenResponse = accessTokenResponse };
        }

        private async Task<AuthorizationCodeGrant> GetCodeGrantAsync(string code, string clientId, string codeVerifier)
        {
            var codeGrant = await _codeGrantAccessor.GetCodeGrantAsync(code);

            if (codeGrant.Expires < DateTimeOffset.UtcNow)
            {
                throw new SecurityException("Grant has expired");
            }

            if (codeGrant.ClientId != clientId)
            {
                throw new SecurityException("Client id not matching");
            }

            // Validate code
            var challengeBytes = SHA256.HashData(Encoding.UTF8.GetBytes(codeVerifier));
            var codeChallenge = WebEncoders.Base64UrlEncode(challengeBytes);

            if (!SecretComparer.FixedTimeEquals(codeChallenge, codeGrant.CodeChallenge))
            {
                throw new SecurityException("Code verifier is not matching code challenge");
            }

            return codeGrant;
        }

        /// <summary>
        /// Returns an authorization code when the user has already given a valid (unexpired)
        /// consent for the requested scope, creating the code grant in the process. Returns an
        /// empty string when there is no valid consent, so the caller can present the consent
        /// screen.
        /// </summary>
        public async Task<string> GetCodeForExistingConsentAsync(Client client, ClaimsPrincipal user, AuthorizeModel model)
        {
            var subjectId = GetSubjectId(user);

            var consent = await _codeGrantAccessor.GetConsentAsync(client.ClientId, subjectId, model.Scope);

            if (consent is null || consent.Expires < DateTimeOffset.UtcNow)
            {
                // No (valid) consent — the caller must present the consent screen.
                return string.Empty;
            }

            // A valid consent exists — issue the code without prompting again.
            return await CreateCodeAndStoreCodeGrantAsync(client, user, model);
        }

        /// <summary>
        /// Records the user's consent for the requested scope, honoring the client's
        /// <see cref="Client.SaveConsent"/> and <see cref="Client.SavedConsentLifetime"/>
        /// settings. Clients that do not save consent are a no-op (they always prompt).
        /// </summary>
        public async Task SaveConsentAsync(Client client, ClaimsPrincipal user, AuthorizeModel model)
        {
            if (!client.SaveConsent)
            {
                return;
            }

            var subjectId = GetSubjectId(user);

            await _codeGrantAccessor.SaveConsentAsync(new PersistedGrant
            {
                ClientId = client.ClientId,
                SubjectId = subjectId,
                Scope = model.Scope,
                Created = DateTimeOffset.UtcNow,
                Expires = DateTimeOffset.UtcNow.AddMinutes(client.SavedConsentLifetime),
            });
        }

        private static string GetSubjectId(ClaimsPrincipal user)
        {
            if (!user.Claims.Any(m => m.Type == "sub"))
            {
                throw new SecurityException("sub claim not found");
            }

            var subjectId = user.FindFirstValue("sub");

            if (string.IsNullOrEmpty(subjectId))
            {
                throw new SecurityException("sub claim empty is not supported");
            }

            return subjectId;
        }

        public async Task<string> CreateCodeAndStoreCodeGrantAsync(Client client, ClaimsPrincipal user, AuthorizeModel model)
        {
            if (!AbnfValidationHelper.IsValid(model.CodeChallenge, 43, 128))
            {
                // Code verifier is not valid
                throw new SecurityException("Code challenge is not valid");
            }

            var grant = new AuthorizationCodeGrant
            {
                ClientId = client.ClientId,
                Code = _randomStringGenerator.GetRandomString(15),
                CodeChallenge = model.CodeChallenge,
                CodeChallengeMethod = model.CodeChallengeMethod,
                Nonce = model.Nonce,
                RedirectUri = model.RedirectUri,
                Scope = model.Scope,
                State = model.State,
                FamilyId = Guid.NewGuid(),
                Expires = DateTimeOffset.UtcNow.AddSeconds(client.AuthorityCodeLifetime),
                Created = DateTimeOffset.UtcNow,
                AuthTime = GetAuthTime(user),
                Amr = GetAmr(user),
                SessionId = GetSessionId(user),
                Acr = GetAcr(user),
                // OIDC-009: the claims parameter is validated in the controller
                // (a JSON object of claim names); it is carried on the grant so
                // the token endpoint can filter the ID token's claims and enforce
                // essential claims.
                Claims = model.Claims
            };

            SetSubjectId(user, grant);

            await _codeGrantAccessor.SaveCodeGrantAsync(grant);

            return grant.Code;
        }

        private static void SetSubjectId(ClaimsPrincipal user, AuthorizationCodeGrant grant)
        {
            grant.SubjectId = GetSubjectId(user);
        }

        /// <summary>
        /// OIDC-004: reads the <c>auth_time</c> claim (the time of the last
        /// end-user authentication, captured at login) from the user principal.
        /// The claim is stored as Unix seconds; returns null when the claim is
        /// missing or unparseable, in which case the ID token omits <c>auth_time</c>.
        /// </summary>
        private static DateTimeOffset? GetAuthTime(ClaimsPrincipal user)
        {
            var authTime = user.FindFirstValue("auth_time");

            return long.TryParse(authTime, out var value) ? DateTimeOffset.FromUnixTimeSeconds(value) : null;
        }

        /// <summary>
        /// OIDC-005: reads the <c>amr</c> claims (the authentication methods
        /// used in the last end-user authentication, e.g. "pwd", "otp") from
        /// the user principal. Returns them space-separated (same convention
        /// as <c>Scope</c>); empty when no method was recorded, in which case
        /// the ID token omits <c>amr</c>.
        /// </summary>
        private static string GetAmr(ClaimsPrincipal user)
        {
            return string.Join(' ', user.FindAll("amr").Select(m => m.Value).Where(m => !string.IsNullOrEmpty(m)));
        }

        /// <summary>
        /// OIDC-007: reads the <c>sid</c> claim (the session identifier,
        /// generated at login) from the user principal. Returns empty when the
        /// claim is missing, in which case the ID token omits <c>sid</c>.
        /// </summary>
        private static string GetSessionId(ClaimsPrincipal user)
        {
            var sessionId = user.FindFirstValue("sid");

            return sessionId ?? string.Empty;
        }

        /// <summary>
        /// OIDC-008: reads the <c>acr</c> claim (the Authentication Context
        /// Class reached by the last end-user authentication, captured at login)
        /// from the user principal. Returns empty when the claim is missing, in
        /// which case the ID token omits <c>acr</c>.
        /// </summary>
        private static string GetAcr(ClaimsPrincipal user)
        {
            var acr = user.FindFirstValue("acr");

            return acr ?? string.Empty;
        }
    }
}

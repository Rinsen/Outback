using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Models;

namespace Rinsen.IdentityProvider.Outback;

/// <summary>
/// STD-001: the persistent (EF) implementation of
/// <see cref="IPushedAuthorizationRequestStore"/>. Registered by
/// <c>AddRinsenIdentity</c> so the PAR endpoint stores requests in the
/// database.
/// </summary>
public class PushedAuthorizationRequestStore : IPushedAuthorizationRequestStore
{
    private readonly OutbackDbContext _outbackDbContext;

    public PushedAuthorizationRequestStore(OutbackDbContext outbackDbContext)
    {
        _outbackDbContext = outbackDbContext;
    }

    public async Task SaveAsync(PushedAuthorizationRequest request)
    {
        var client = await _outbackDbContext.Clients
            .AsNoTracking()
            .SingleOrDefaultAsync(m => m.ClientId == request.ClientId && m.Deleted == null);

        if (client is null)
        {
            throw new Exception($"Client {request.ClientId} not found");
        }

        var parameters = request.Parameters;

        var entity = new OutbackPushedAuthorizationRequest
        {
            ClientId = client.Id,
            RequestUri = request.RequestUri,
            ResponseType = parameters.ResponseType,
            Scope = parameters.Scope,
            RedirectUri = parameters.RedirectUri,
            State = parameters.State,
            CodeChallenge = parameters.CodeChallenge,
            CodeChallengeMethod = parameters.CodeChallengeMethod,
            Nonce = parameters.Nonce,
            Prompt = parameters.Prompt,
            MaxAge = parameters.MaxAge,
            AcrValues = parameters.AcrValues,
            Claims = parameters.Claims,
            ResponseMode = parameters.ResponseMode,
            Created = request.Created,
            Expires = request.Expires,
        };

        _outbackDbContext.PushedAuthorizationRequests.Add(entity);
        await _outbackDbContext.SaveChangesAsync();
    }

    public async Task<PushedAuthorizationRequest?> ConsumeAsync(string requestUri)
    {
        var entity = await _outbackDbContext.PushedAuthorizationRequests
            .Include(m => m.Client)
            .AsNoTracking()
            .SingleOrDefaultAsync(m => m.RequestUri == requestUri);

        if (entity is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;

        // Single-use and expiry are enforced atomically (RFC 9126 §2.1.1): the
        // UPDATE only affects the row when it has not already been consumed and
        // is not expired. A second consumer (or an expired request) gets zero
        // affected rows.
        var affected = await _outbackDbContext.PushedAuthorizationRequests
            .Where(m => m.Id == entity.Id && m.Used == null && m.Expires > now)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Used, now));

        if (affected == 0)
        {
            return null;
        }

        var clientId = entity.Client?.ClientId ?? string.Empty;

        return new PushedAuthorizationRequest
        {
            RequestUri = entity.RequestUri,
            ClientId = clientId,
            Parameters = new AuthorizeModel
            {
                ClientId = clientId,
                ResponseType = entity.ResponseType,
                Scope = entity.Scope,
                RedirectUri = entity.RedirectUri,
                State = entity.State,
                CodeChallenge = entity.CodeChallenge,
                CodeChallengeMethod = entity.CodeChallengeMethod,
                Nonce = entity.Nonce,
                Prompt = entity.Prompt,
                MaxAge = entity.MaxAge,
                AcrValues = entity.AcrValues,
                Claims = entity.Claims,
                ResponseMode = entity.ResponseMode,
            },
            Created = entity.Created,
            Expires = entity.Expires,
            Used = now,
        };
    }
}

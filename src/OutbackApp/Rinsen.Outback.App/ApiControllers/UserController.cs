using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Rinsen.IdentityProvider;
using Rinsen.Outback.App.Models;

namespace Rinsen.Outback.App.ApiControllers;

[ApiController]
[Route("Outback/api/[controller]")]
[Authorize(Policy = "AdminsOnly")]
[TypeFilter(typeof(UserExceptionFilter))]
public class UserController : Controller
{
    private readonly IUserService _userService;
    private readonly IUserActivityService _userActivityService;
    private readonly IdentityOptions _identityOptions;

    public UserController(IUserService userService, IUserActivityService userActivityService, IdentityOptions identityOptions)
    {
        _userService = userService;
        _userActivityService = userActivityService;
        _identityOptions = identityOptions;
    }

    [HttpGet]
    [EndpointDescription("Get a list of all users")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<ActionResult<List<User>>> GetAll()
    {
        return await _userService.GetAllAsync();
    }

    [HttpGet("Count")]
    [EndpointDescription("Get the number of users")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    public async Task<ActionResult<int>> GetCount()
    {
        return Ok(await _userService.CountAsync());
    }

    [HttpGet("{id}")]
    [EndpointDescription("Get a specific user by identity id")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult<User>> GetById(Guid id)
    {
        return await _userService.GetAsync(id);
    }

    [HttpPost]
    [EndpointDescription("Create a user with a local account")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<User>> Create([Required] CreateUser createUser)
    {
        var user = await _userService.CreateAsync(createUser.GivenName, createUser.Surname, createUser.Email, createUser.PhoneNumber, createUser.Password);

        return CreatedAtAction(nameof(GetById),
            new { id = user.IdentityId }, user);
    }

    [HttpPut("{id}")]
    [EndpointDescription("Update a user")]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult> Update(Guid id, [FromBody][Required] UpdateUser updateUser)
    {
        await _userService.UpdateAsync(id, updateUser.GivenName, updateUser.Surname, updateUser.Email, updateUser.PhoneNumber, updateUser.IsAdministrator, updateUser.IsDisabled);

        return Ok();
    }

    [HttpPost("{id}/Password")]
    [EndpointDescription("Reset the password of a user")]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult> ResetPassword(Guid id, [FromBody][Required] ResetPassword resetPassword)
    {
        await _userService.ResetPasswordAsync(id, resetPassword.Password);

        return Ok();
    }

    [HttpPost("{id}/Totp/Enable")]
    [EndpointDescription("Enable TOTP two-factor authentication for a user and return the base32 secret (revealed only once)")]
    [EnableRateLimiting(RateLimitingPolicies.Credentials)]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType(409)]
    public async Task<ActionResult<EnableTotpResult>> EnableTotp(Guid id)
    {
        var secret = await _userService.EnableTotpAsync(id);

        return Ok(new EnableTotpResult { Secret = secret, Issuer = _identityOptions.TotpIssuer });
    }

    [HttpPost("{id}/Totp/Rotate")]
    [EndpointDescription("Rotate the user's TOTP secret: issue a fresh secret (revealed once) and invalidate the previous one")]
    [EnableRateLimiting(RateLimitingPolicies.Credentials)]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult<EnableTotpResult>> RotateTotp(Guid id)
    {
        var secret = await _userService.RotateTotpAsync(id);

        return Ok(new EnableTotpResult { Secret = secret, Issuer = _identityOptions.TotpIssuer });
    }

    [HttpPost("{id}/Totp/Disable")]
    [EndpointDescription("Disable TOTP two-factor authentication for a user (wipes the stored secret)")]
    [EnableRateLimiting(RateLimitingPolicies.Credentials)]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult> DisableTotp(Guid id)
    {
        await _userService.DisableTotpAsync(id);

        return Ok();
    }

    [HttpDelete("{id}")]
    [EndpointDescription("Delete a user (soft delete)")]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult> Delete(Guid id)
    {
        await _userService.DeleteAsync(id);

        return Ok();
    }

    [HttpGet("{id}/Sessions")]
    [EndpointDescription("Get a list of a user's active sessions")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult<List<UserSessionModel>>> GetSessions(Guid id)
    {
        var sessions = await _userActivityService.GetActiveSessionsAsync(id);

        return Ok(sessions.Select(MapToUserSessionModel).ToList());
    }

    [HttpPost("{id}/Sessions/{sessionId}/Revoke")]
    [EndpointDescription("Revoke one of a user's active sessions")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult> RevokeSession(Guid id, string sessionId)
    {
        await _userActivityService.RevokeSessionAsync(id, sessionId);

        return Ok();
    }

    [HttpPost("{id}/Sessions/RevokeAll")]
    [EndpointDescription("Revoke all of a user's active sessions")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult> RevokeAllSessions(Guid id)
    {
        await _userActivityService.RevokeAllSessionsAsync(id);

        return Ok();
    }

    [HttpGet("{id}/Grants")]
    [EndpointDescription("Get a list of a user's active grants across all grant kinds")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult<List<UserGrantModel>>> GetGrants(Guid id)
    {
        var grants = await _userActivityService.GetActiveGrantsAsync(id);

        return Ok(grants.Select(MapToUserGrantModel).ToList());
    }

    [HttpPost("{id}/Grants/{kind}/{grantId}/Revoke")]
    [EndpointDescription("Revoke one of a user's active grants of the given kind")]
    [ProducesResponseType(200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult> RevokeGrant(Guid id, string kind, int grantId)
    {
        await _userActivityService.RevokeGrantAsync(id, kind, grantId);

        return Ok();
    }

    [HttpPost("{id}/Grants/RevokeAll")]
    [EndpointDescription("Revoke all of a user's active grants across all grant kinds")]
    [ProducesResponseType(200)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    public async Task<ActionResult> RevokeAllGrants(Guid id)
    {
        await _userActivityService.RevokeAllGrantsAsync(id);

        return Ok();
    }

    private static UserSessionModel MapToUserSessionModel(Session session)
    {
        return new UserSessionModel
        {
            SessionId = session.SessionId,
            IpAddress = session.IpAddress,
            UserAgent = session.UserAgent,
            Created = session.Created,
            Updated = session.Updated,
            Expires = session.Expires,
        };
    }

    private static UserGrantModel MapToUserGrantModel(UserGrant grant)
    {
        return new UserGrantModel
        {
            Kind = grant.Kind,
            GrantId = grant.GrantId,
            ClientId = grant.ClientId,
            ClientName = grant.ClientName,
            Scope = grant.Scope,
            Created = grant.Created,
            Expires = grant.Expires,
        };
    }
}

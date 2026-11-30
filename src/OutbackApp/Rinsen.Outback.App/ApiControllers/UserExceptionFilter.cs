using System;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Rinsen.IdentityProvider;
using Rinsen.IdentityProvider.Exceptions;

namespace Rinsen.Outback.App.ApiControllers;

/// <summary>
/// Maps the domain exceptions thrown by IUserService to API responses:
/// guard-rail violations (self protection, last admin) and duplicate
/// identities/login ids become 400 with a { detail } body, missing users
/// become 404. The detail field is what js/core/http.js surfaces to the user.
/// </summary>
public class UserExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        switch (context.Exception)
        {
            case SelfProtectionException selfProtection:
                context.Result = new BadRequestObjectResult(new { detail = selfProtection.Message });
                context.ExceptionHandled = true;
                break;

            case LastAdminException lastAdmin:
                context.Result = new BadRequestObjectResult(new { detail = lastAdmin.Message });
                context.ExceptionHandled = true;
                break;

            case UserNotFoundException userNotFound:
                context.Result = new NotFoundObjectResult(new { detail = userNotFound.Message });
                context.ExceptionHandled = true;
                break;

            case ActivityItemNotFoundException activityItemNotFound:
                // A session/grant that is not found — or that belongs to a
                // different user — is reported identically so the API does not
                // reveal whether the item exists for another identity.
                context.Result = new NotFoundObjectResult(new { detail = activityItemNotFound.Message });
                context.ExceptionHandled = true;
                break;

            case ArgumentException argument:
                context.Result = new BadRequestObjectResult(new { detail = argument.Message });
                context.ExceptionHandled = true;
                break;

            case IdentityAlreadyExistException identityExists:
                context.Result = new BadRequestObjectResult(new { detail = identityExists.Message });
                context.ExceptionHandled = true;
                break;

            case LocalAccountAlreadyExistException accountExists:
                context.Result = new BadRequestObjectResult(new { detail = accountExists.Message });
                context.ExceptionHandled = true;
                break;

            case TotpSecretAlreadyRevealedException alreadyRevealed:
                // ADM-024: the TOTP secret was already shown once. 409 signals
                // the conflict; the detail tells the caller to rotate or
                // disable + re-enable.
                context.Result = new ConflictObjectResult(new { detail = alreadyRevealed.Message });
                context.ExceptionHandled = true;
                break;
        }
    }
}

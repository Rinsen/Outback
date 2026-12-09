using System;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Rinsen.Outback.App.ApiControllers;

/// <summary>
/// Maps the domain exceptions thrown by ClientService to API responses:
/// invalid input (for example a <c>backchannel_logout_uri</c> that fails
/// validation) becomes 400 with a { detail } body. The detail field is what
/// the admin UI surfaces to the user.
/// </summary>
public class ClientExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        switch (context.Exception)
        {
            case ArgumentException argument:
                context.Result = new BadRequestObjectResult(new { detail = argument.Message });
                context.ExceptionHandled = true;
                break;
        }
    }
}

using System.Security.Claims;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Api.Filters;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public class RequirePasskeyStepUpAttribute : Attribute, IAsyncActionFilter
{
    public RequirePasskeyStepUpAttribute(string purpose = "admin_critical")
    {
        Purpose = purpose;
    }

    public string Purpose { get; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        var role = user.FindFirstValue(ClaimTypes.Role);
        if (!string.Equals(role, Const.DEFAULT_GROUP_ID_ADMINISTRATOR_CODE, StringComparison.Ordinal))
        {
            await next();
            return;
        }

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var grant = context.HttpContext.Request.Headers["X-Passkey-StepUp"].ToString();
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(grant))
        {
            context.Result = new ObjectResult(new
            {
                success = false,
                message = "Passkey step-up is required for this action.",
                code = "PASSKEY_STEPUP_REQUIRED"
            })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
            return;
        }

        var passkeyService = context.HttpContext.RequestServices.GetRequiredService<IPasskeyService>();
        var valid = await passkeyService.ValidateStepUpGrantAsync(userId, Purpose, grant, context.HttpContext.RequestAborted);
        if (!valid)
        {
            context.Result = new ObjectResult(new
            {
                success = false,
                message = "Passkey step-up is invalid or expired. Please verify your passkey again.",
                code = "PASSKEY_STEPUP_REQUIRED"
            })
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
            return;
        }

        await next();
    }
}

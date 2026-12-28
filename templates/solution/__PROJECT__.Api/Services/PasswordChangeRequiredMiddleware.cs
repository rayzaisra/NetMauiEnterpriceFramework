using System.Security.Claims;
using System.Text.Json;

using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Api.Services;

public class PasswordChangeRequiredMiddleware
{
    private static readonly string[] WhitelistedPaths =
    {
        "/api/auth/change-password",
        "/api/auth/first-login/change-password",
        "/api/auth/me",
        "/api/auth/logout",
        "/api/auth/session-time",
        "/api/auth/activate",
        "/api/auth/activate/validate",
    };

    private readonly RequestDelegate _next;

    public PasswordChangeRequiredMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(
        HttpContext context,
        IUnitOfWork unitOfWork,
        ISecurityPolicyProvider securityPolicyProvider)
    {
        if (context.User.Identity?.IsAuthenticated == true && !IsWhitelisted(context.Request.Path))
        {
            var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var requiresChange = string.Equals(
                context.User.FindFirst("password_change_required")?.Value,
                "1",
                StringComparison.Ordinal);

            if (!requiresChange && !string.IsNullOrWhiteSpace(userId))
            {
                var user = await unitOfWork.UmUserApp.GetByIdAsync(userId);
                if (user != null && user.isActive == true && user.isDeleted != true)
                {
                    var policy = await securityPolicyProvider.GetAsync(context.RequestAborted);
                    if (policy.PasswordExpiryDays > 0)
                    {
                        var lastChange = user.last_password_change_date ?? DateTime.Now.AddDays(-7);
                        requiresChange = DateTime.Now >= lastChange.AddDays(policy.PasswordExpiryDays);
                    }
                }
            }

            if (requiresChange)
            {
                await WriteForbiddenAsync(
                    context,
                    "Password has expired. Please change your password.",
                    "Password change required.");
                return;
            }
        }

        await _next(context);
    }

    private static bool IsWhitelisted(PathString path)
    {
        var value = path.Value ?? string.Empty;
        return WhitelistedPaths.Any(candidate =>
            string.Equals(candidate, value, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task WriteForbiddenAsync(HttpContext context, string message, string error)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";
        var response = new ApiResponse<string>
        {
            Success = false,
            Message = message,
            Code = Const.ERROR_CODE,
            Errors = new List<ApiError>
            {
                new() { Field = string.Empty, Message = error },
            },
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(
            response,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }
}

using System.Security.Claims;

using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Api.Hubs;

public sealed class SessionValidationHubFilter : IHubFilter
{
    private readonly IServiceScopeFactory _scopeFactory;

    public SessionValidationHubFilter(IServiceScopeFactory scopeFactory)
        => _scopeFactory = scopeFactory;

    public async Task OnConnectedAsync(
        HubLifetimeContext context,
        Func<HubLifetimeContext, Task> next)
    {
        if (!await IsSessionActiveAsync(context.Context))
        {
            context.Context.Abort();
            throw new HubException("Session is no longer active.");
        }

        await next(context);
    }

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (!await IsSessionActiveAsync(invocationContext.Context))
        {
            invocationContext.Context.Abort();
            throw new HubException("Session is no longer active.");
        }

        return await next(invocationContext);
    }

    public Task OnDisconnectedAsync(
        HubLifetimeContext context,
        Exception? exception,
        Func<HubLifetimeContext, Exception?, Task> next)
        => next(context, exception);

    private async Task<bool> IsSessionActiveAsync(HubCallerContext context)
    {
        var userId = context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var sessionId = context.User?.FindFirst("session_id")?.Value;
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        using var scope = _scopeFactory.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var flag = await unitOfWork.UmUserAppFlag.GetByUserIdAsync(userId);
        if (flag == null
            || flag.is_login != true
            || !string.Equals(flag.session_id, sessionId, StringComparison.Ordinal))
        {
            return false;
        }

        var session = await unitOfWork.UmUserAppSession.GetByUserIdAsync(userId);
        return session != null
               && string.Equals(session.session_id, sessionId, StringComparison.Ordinal);
    }
}

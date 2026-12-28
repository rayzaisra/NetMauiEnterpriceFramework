using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Api.Hubs;

[Authorize]
public class UserHub : Hub
{
    private readonly IUnitOfWork _unitOfWork;

    public UserHub(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

    public override async Task OnConnectedAsync()
    {
        var userId = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var sessionId = Context.User?.FindFirst("session_id")?.Value;
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(sessionId))
        {
            Context.Abort();
            throw new HubException("Session is no longer active.");
        }

        var flag = await _unitOfWork.UmUserAppFlag.GetByUserIdAsync(userId);
        var session = await _unitOfWork.UmUserAppSession.GetByUserIdAsync(userId);
        if (flag == null
            || flag.is_login != true
            || !string.Equals(flag.session_id, sessionId, StringComparison.Ordinal)
            || session == null
            || !string.Equals(session.session_id, sessionId, StringComparison.Ordinal))
        {
            Context.Abort();
            throw new HubException("Session is no longer active.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, userId);
        await Groups.AddToGroupAsync(Context.ConnectionId, $"{userId}:{sessionId}");
        await base.OnConnectedAsync();
    }
}

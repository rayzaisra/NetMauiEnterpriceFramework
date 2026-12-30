using Microsoft.EntityFrameworkCore;

using __PROJECT__.Application.Interfaces.Repositories;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Infrastructure.Data;

namespace __PROJECT__.Infrastructure.Repositories.Auth;

public class UmUserBrowserSessionRepository : IUmUserBrowserSessionRepository
{
    private readonly __PROJECT__DbContext _context;

    public UmUserBrowserSessionRepository(__PROJECT__DbContext context) => _context = context;

    public Task<um_user_browser_session?> GetActiveByBrowserIdAsync(
        string browserId,
        CancellationToken cancellationToken = default)
        => _context.um_user_browser_session
            .Where(e => e.browser_id == browserId && e.is_active == true)
            .OrderByDescending(e => e.created_date)
            .FirstOrDefaultAsync(cancellationToken);

    public Task AddAsync(
        um_user_browser_session entity,
        CancellationToken cancellationToken = default)
        => _context.um_user_browser_session.AddAsync(entity, cancellationToken).AsTask();

    public Task UpdateAsync(
        um_user_browser_session entity,
        CancellationToken cancellationToken = default)
    {
        _context.um_user_browser_session.Update(entity);
        return Task.CompletedTask;
    }

    public Task DeactivateByBrowserIdAsync(
        string browserId,
        DateTime endedDate,
        CancellationToken cancellationToken = default)
        => _context.um_user_browser_session
            .Where(e => e.browser_id == browserId && e.is_active == true)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(e => e.is_active, false)
                    .SetProperty(e => e.ended_date, (DateTime?)endedDate)
                    .SetProperty(e => e.session_id, (string?)null),
                cancellationToken);

    public Task DeactivateBySessionIdAsync(
        string sessionId,
        DateTime endedDate,
        CancellationToken cancellationToken = default)
        => _context.um_user_browser_session
            .Where(e => e.session_id == sessionId && e.is_active == true)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(e => e.is_active, false)
                    .SetProperty(e => e.ended_date, (DateTime?)endedDate)
                    .SetProperty(e => e.session_id, (string?)null),
                cancellationToken);

    public Task DeactivateByUserIdAsync(
        string userId,
        DateTime endedDate,
        CancellationToken cancellationToken = default)
        => _context.um_user_browser_session
            .Where(e => e.user_id == userId && e.is_active == true)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(e => e.is_active, false)
                    .SetProperty(e => e.ended_date, (DateTime?)endedDate)
                    .SetProperty(e => e.session_id, (string?)null),
                cancellationToken);
}

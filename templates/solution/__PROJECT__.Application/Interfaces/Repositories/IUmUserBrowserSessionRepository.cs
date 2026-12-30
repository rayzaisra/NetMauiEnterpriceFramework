using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface IUmUserBrowserSessionRepository
{
    Task<um_user_browser_session?> GetActiveByBrowserIdAsync(
        string browserId,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        um_user_browser_session entity,
        CancellationToken cancellationToken = default);

    Task UpdateAsync(
        um_user_browser_session entity,
        CancellationToken cancellationToken = default);

    Task DeactivateByBrowserIdAsync(
        string browserId,
        DateTime endedDate,
        CancellationToken cancellationToken = default);

    Task DeactivateBySessionIdAsync(
        string sessionId,
        DateTime endedDate,
        CancellationToken cancellationToken = default);

    Task DeactivateByUserIdAsync(
        string userId,
        DateTime endedDate,
        CancellationToken cancellationToken = default);
}

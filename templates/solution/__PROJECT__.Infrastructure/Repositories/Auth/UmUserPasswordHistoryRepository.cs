using Microsoft.EntityFrameworkCore;

using __PROJECT__.Application.Interfaces.Repositories;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Infrastructure.Data;

namespace __PROJECT__.Infrastructure.Repositories.Auth;

public class UmUserPasswordHistoryRepository : IUmUserPasswordHistoryRepository
{
    private readonly __PROJECT__DbContext _context;

    public UmUserPasswordHistoryRepository(__PROJECT__DbContext context) => _context = context;

    public async Task<List<um_user_password_history>> GetRecentByUserAsync(
        string userId,
        int take,
        CancellationToken cancellationToken = default)
    {
        if (take <= 0)
        {
            return new List<um_user_password_history>();
        }

        return await _context.um_user_password_history
            .Where(e => e.user_id == userId)
            .OrderByDescending(e => e.created_date)
            .ThenByDescending(e => e.id)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public Task AddAsync(um_user_password_history entity, CancellationToken cancellationToken = default)
        => _context.um_user_password_history.AddAsync(entity, cancellationToken).AsTask();
}

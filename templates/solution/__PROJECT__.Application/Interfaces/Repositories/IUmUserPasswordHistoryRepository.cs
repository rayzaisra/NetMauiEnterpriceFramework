using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface IUmUserPasswordHistoryRepository
{
    Task<List<um_user_password_history>> GetRecentByUserAsync(
        string userId,
        int take,
        CancellationToken cancellationToken = default);

    Task AddAsync(um_user_password_history entity, CancellationToken cancellationToken = default);
}

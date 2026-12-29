using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface IScreenMenuRepository
{
    Task<tb_screen_menu?> GetByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(string id, CancellationToken cancellationToken = default);
    Task<bool> ChildExistsAsync(string childId, CancellationToken cancellationToken = default);
    Task<bool> ImportExistsAsync(string importId, CancellationToken cancellationToken = default);
}

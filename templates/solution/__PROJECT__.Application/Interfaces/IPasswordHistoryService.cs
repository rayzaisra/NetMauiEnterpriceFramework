namespace __PROJECT__.Application.Interfaces;

public interface IPasswordHistoryService
{
    Task<bool> IsPasswordReusedAsync(
        string userId,
        string? currentHash,
        string candidatePassword,
        CancellationToken cancellationToken = default);

    Task RecordPasswordAsync(
        string userId,
        string? previousHash,
        string? createdBy,
        CancellationToken cancellationToken = default);
}

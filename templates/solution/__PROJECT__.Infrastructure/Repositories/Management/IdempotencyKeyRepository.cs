using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

using __PROJECT__.Application.Interfaces.Repositories;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Infrastructure.Data;

namespace __PROJECT__.Infrastructure.Repositories.Management;

public class IdempotencyKeyRepository : IIdempotencyKeyRepository
{
    private readonly __PROJECT__DbContext _context;

    public IdempotencyKeyRepository(__PROJECT__DbContext context) => _context = context;

    public Task<tb_idempotency_key?> GetAsync(
        string userId,
        string method,
        string path,
        string key,
        CancellationToken cancellationToken = default)
        => _context.tb_idempotency_key
            .AsNoTracking()
            .FirstOrDefaultAsync(
                e => e.user_id == userId && e.method == method && e.path == path && e.key == key,
                cancellationToken);

    public async Task<bool> TryInsertAsync(
        tb_idempotency_key entity,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [dbo].[tb_idempotency_key]
                    ([id], [user_id], [method], [path], [key], [request_hash], [status_code], [response_body], [created_date], [expires_date])
                VALUES
                    ({entity.id}, {entity.user_id}, {entity.method}, {entity.path}, {entity.key}, {entity.request_hash},
                     {entity.status_code}, {entity.response_body}, {entity.created_date}, {entity.expires_date});
                """, cancellationToken);
            return true;
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            return false;
        }
    }

    public Task<bool> TryUpdateResponseAsync(
        Guid id,
        int statusCode,
        string responseBody,
        CancellationToken cancellationToken = default)
        => UpdateResponseCoreAsync(id, statusCode, responseBody, cancellationToken);

    public Task<int> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
        => _context.tb_idempotency_key
            .Where(e => e.id == id)
            .ExecuteDeleteAsync(cancellationToken);

    public Task<int> DeleteExpiredAsync(DateTime now, CancellationToken cancellationToken = default)
        => _context.tb_idempotency_key
            .Where(e => e.expires_date != null && e.expires_date <= now)
            .ExecuteDeleteAsync(cancellationToken);

    private async Task<bool> UpdateResponseCoreAsync(
        Guid id,
        int statusCode,
        string responseBody,
        CancellationToken cancellationToken)
    {
        var affected = await _context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [dbo].[tb_idempotency_key]
            SET [status_code] = {statusCode},
                [response_body] = {responseBody}
            WHERE [id] = {id};
            """, cancellationToken);
        return affected > 0;
    }
}

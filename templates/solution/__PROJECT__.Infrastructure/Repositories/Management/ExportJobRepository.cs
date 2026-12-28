using Microsoft.EntityFrameworkCore;

using __PROJECT__.Application.Interfaces.Repositories;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;
using __PROJECT__.Infrastructure.Data;

namespace __PROJECT__.Infrastructure.Repositories.Management;

public class ExportJobRepository : IExportJobRepository
{
    private readonly __PROJECT__DbContext _context;

    public ExportJobRepository(__PROJECT__DbContext context) => _context = context;

    public Task AddAsync(tb_export_job entity, CancellationToken cancellationToken = default)
        => _context.tb_export_job.AddAsync(entity, cancellationToken).AsTask();

    public Task<tb_export_job?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        => _context.tb_export_job
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.id == id, cancellationToken);

    public Task<tb_export_job?> GetByFileNameAsync(
        string fileName,
        CancellationToken cancellationToken = default)
        => _context.tb_export_job
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.file_name == fileName, cancellationToken);

    public Task<int> CountActiveByUserAsync(
        string userId,
        DateTime now,
        CancellationToken cancellationToken = default)
        => _context.tb_export_job
            .AsNoTracking()
            .CountAsync(
                e => e.user_id == userId
                     && (e.status == Const.ExportJobStatus.QUEUED || e.status == Const.ExportJobStatus.PROCESSING)
                     && (e.expires_date == null || e.expires_date > now),
                cancellationToken);

    public async Task<bool> TryMarkProcessingAsync(
        Guid id,
        DateTime now,
        CancellationToken cancellationToken = default)
    {
        var affected = await _context.tb_export_job
            .Where(e => e.id == id
                        && e.status == Const.ExportJobStatus.QUEUED
                        && (e.expires_date == null || e.expires_date > now))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(e => e.status, Const.ExportJobStatus.PROCESSING),
                cancellationToken);
        return affected > 0;
    }

    public Task MarkCompletedAsync(Guid id, CancellationToken cancellationToken = default)
        => _context.tb_export_job
            .Where(e => e.id == id && e.status == Const.ExportJobStatus.PROCESSING)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(e => e.status, Const.ExportJobStatus.COMPLETED),
                cancellationToken);

    public Task MarkFailedAsync(Guid id, CancellationToken cancellationToken = default)
        => _context.tb_export_job
            .Where(e => e.id == id
                        && (e.status == Const.ExportJobStatus.QUEUED
                            || e.status == Const.ExportJobStatus.PROCESSING))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(e => e.status, Const.ExportJobStatus.FAILED),
                cancellationToken);

    public Task<List<tb_export_job>> GetExpiredAsync(
        DateTime now,
        int maxItems,
        CancellationToken cancellationToken = default)
        => _context.tb_export_job
            .AsNoTracking()
            .Where(e => e.expires_date != null && e.expires_date <= now)
            .OrderBy(e => e.expires_date)
            .Take(Math.Max(1, maxItems))
            .ToListAsync(cancellationToken);

    public Task<int> DeleteByIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return Task.FromResult(0);
        }

        var idList = ids.ToList();
        return _context.tb_export_job
            .Where(e => idList.Contains(e.id))
            .ExecuteDeleteAsync(cancellationToken);
    }
}

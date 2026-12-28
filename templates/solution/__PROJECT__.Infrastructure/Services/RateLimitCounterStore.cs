using System.Globalization;

using AspNetCoreRateLimit;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using __PROJECT__.Infrastructure.Data;

namespace __PROJECT__.Infrastructure.Services;

public sealed class RateLimitCounterStore : IRateLimitCounterStore
{
    private readonly IServiceScopeFactory _scopeFactory;

    public RateLimitCounterStore(IServiceScopeFactory scopeFactory)
        => _scopeFactory = scopeFactory;

    public async Task<bool> ExistsAsync(string id, CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AuditLogDbContext>();
        var now = DateTime.UtcNow;
        return await context.tb_rate_limit_counter
            .AnyAsync(e => e.counter_key == id && e.expires_at > now, cancellationToken);
    }

    public async Task<RateLimitCounter?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AuditLogDbContext>();
        var now = DateTime.UtcNow;
        var row = await context.tb_rate_limit_counter
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.counter_key == id && e.expires_at > now, cancellationToken);

        if (row == null)
        {
            return null;
        }

        var duration = ParseDuration(row.period);
        var expiresAt = DateTime.SpecifyKind(row.expires_at, DateTimeKind.Utc);
        return new RateLimitCounter
        {
            Timestamp = expiresAt - duration,
            Count = row.count,
        };
    }

    public async Task RemoveAsync(string id, CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AuditLogDbContext>();
        await context.tb_rate_limit_counter
            .Where(e => e.counter_key == id)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task SetAsync(
        string id,
        RateLimitCounter? entry,
        TimeSpan? expirationTime = null,
        CancellationToken cancellationToken = default)
    {
        if (!entry.HasValue)
        {
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AuditLogDbContext>();
        var now = DateTime.UtcNow;
        var duration = expirationTime.GetValueOrDefault(TimeSpan.FromMinutes(1));
        if (duration <= TimeSpan.Zero)
        {
            duration = TimeSpan.FromMinutes(1);
        }

        var timestamp = entry.Value.Timestamp;
        if (timestamp == default)
        {
            timestamp = now;
        }
        else if (timestamp.Kind != DateTimeKind.Utc)
        {
            timestamp = timestamp.ToUniversalTime();
        }

        var expiresAt = timestamp.Add(duration);
        var period = duration.ToString("c", CultureInfo.InvariantCulture);
        var count = (long)Math.Ceiling(entry.Value.Count);

        await context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [dbo].[tb_rate_limit_counter]
            SET [count] = {count}, [expires_at] = {expiresAt}
            WHERE [counter_key] = {id} AND [period] = {period};

            IF @@ROWCOUNT = 0
            BEGIN
                BEGIN TRY
                    INSERT INTO [dbo].[tb_rate_limit_counter]
                        ([counter_key], [period], [count], [expires_at])
                    VALUES ({id}, {period}, {count}, {expiresAt});
                END TRY
                BEGIN CATCH
                    IF ERROR_NUMBER() IN (2601, 2627)
                    BEGIN
                        UPDATE [dbo].[tb_rate_limit_counter]
                        SET [count] = {count}, [expires_at] = {expiresAt}
                        WHERE [counter_key] = {id} AND [period] = {period};
                    END
                    ELSE
                        THROW;
                END CATCH
            END
            """, cancellationToken);
    }

    private static TimeSpan ParseDuration(string? period)
    {
        if (!string.IsNullOrWhiteSpace(period)
            && TimeSpan.TryParse(period, CultureInfo.InvariantCulture, out var parsed)
            && parsed > TimeSpan.Zero)
        {
            return parsed;
        }

        return TimeSpan.FromMinutes(1);
    }
}

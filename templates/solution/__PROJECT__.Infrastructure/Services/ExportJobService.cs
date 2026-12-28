using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.Export;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;
using __PROJECT__.Infrastructure.Options;

namespace __PROJECT__.Infrastructure.Services;

public class ExportJobService : IExportJobService
{
    private static readonly Regex SafeFileName = new(@"^[A-Za-z0-9_.-]+$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan IdempotencyTtl = TimeSpan.FromHours(24);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IPermissionService _permissions;
    private readonly IWebHostEnvironment _environment;
    private readonly ExportOptions _options;
    private readonly ILogger<ExportJobService> _logger;

    public ExportJobService(
        IUnitOfWork unitOfWork,
        IPermissionService permissions,
        IWebHostEnvironment environment,
        IOptions<ExportOptions> options,
        ILogger<ExportJobService> logger)
    {
        _unitOfWork = unitOfWork;
        _permissions = permissions;
        _environment = environment;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ExportJobEnqueueResult> EnqueueAsync(
        ExportJobEnqueueRequest request,
        Func<string, Guid, string, Task> enqueue,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.UserId))
        {
            return ErrorResult(401, "Authentication required.");
        }

        var now = DateTime.Now;
        var method = string.IsNullOrWhiteSpace(request.Method)
            ? "POST"
            : request.Method.Trim().ToUpperInvariant();
        var path = Truncate(request.Path, 400);
        var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? null
            : Truncate(request.IdempotencyKey.Trim(), 128);

        Guid? reservationId = null;
        if (idempotencyKey != null)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var existing = await _unitOfWork.IdempotencyKeys.GetAsync(
                    request.UserId,
                    method,
                    path,
                    idempotencyKey,
                    cancellationToken);

                if (existing != null
                    && existing.expires_date != null
                    && existing.expires_date <= now)
                {
                    await _unitOfWork.IdempotencyKeys.DeleteAsync(existing.id, cancellationToken);
                    existing = null;
                }

                if (existing != null)
                {
                    return await ReplayOrWaitAsync(existing, request.RequestHash, cancellationToken);
                }

                var row = new tb_idempotency_key
                {
                    id = Guid.NewGuid(),
                    user_id = request.UserId,
                    method = method,
                    path = path,
                    key = idempotencyKey,
                    request_hash = Truncate(request.RequestHash, 128),
                    status_code = 0,
                    response_body = null,
                    created_date = now,
                    expires_date = now.Add(IdempotencyTtl),
                };

                if (await _unitOfWork.IdempotencyKeys.TryInsertAsync(row, cancellationToken))
                {
                    reservationId = row.id;
                    break;
                }
            }

            if (reservationId == null)
            {
                return ErrorResult(
                    StatusCodes.Status409Conflict,
                    "An export request with this Idempotency-Key is still being processed.");
            }
        }

        var activeJobs = await _unitOfWork.ExportJobs.CountActiveByUserAsync(
            request.UserId,
            now,
            cancellationToken);
        if (activeJobs >= _options.EffectiveMaxActiveJobsPerUser)
        {
            var quotaError = ErrorResult(
                StatusCodes.Status429TooManyRequests,
                $"Export queue limit reached. Maximum {_options.EffectiveMaxActiveJobsPerUser} active export(s) per user.");
            if (reservationId != null)
            {
                await _unitOfWork.IdempotencyKeys.TryUpdateResponseAsync(
                    reservationId.Value,
                    quotaError.StatusCode,
                    quotaError.ResponseBody,
                    cancellationToken);
            }

            return quotaError;
        }

        var jobId = Guid.NewGuid();
        var fileName = string.Format(
            CultureInfo.InvariantCulture,
            request.FileNamePattern,
            jobId.ToString("N"));
        if (!IsSafeFileName(fileName) || fileName.Length > 260)
        {
            if (reservationId != null)
            {
                await _unitOfWork.IdempotencyKeys.DeleteAsync(reservationId.Value, cancellationToken);
            }

            return ErrorResult(StatusCodes.Status400BadRequest, "Invalid export file name.");
        }

        var entity = new tb_export_job
        {
            id = jobId,
            user_id = request.UserId,
            job_type = Truncate(request.JobType, 50),
            file_name = fileName,
            status = Const.ExportJobStatus.QUEUED,
            created_date = now,
            expires_date = now.AddHours(_options.EffectiveRetentionHours),
        };

        try
        {
            await _unitOfWork.ExportJobs.AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            if (reservationId != null)
            {
                await _unitOfWork.IdempotencyKeys.DeleteAsync(reservationId.Value, cancellationToken);
            }

            throw;
        }

        try
        {
            await enqueue(request.UserId, jobId, fileName);
        }
        catch
        {
            await _unitOfWork.ExportJobs.MarkFailedAsync(jobId, cancellationToken);
            if (reservationId != null)
            {
                await _unitOfWork.IdempotencyKeys.DeleteAsync(reservationId.Value, cancellationToken);
            }

            throw;
        }

        var response = new ApiResponse<ExportQueueResultDto>
        {
            Success = true,
            Message = "Export started.",
            Code = Const.SUCCESS_CODE,
            Data = new ExportQueueResultDto
            {
                JobId = jobId.ToString("N"),
                FileName = fileName,
            },
        };
        var body = JsonSerializer.Serialize(response, JsonOptions);

        if (reservationId != null)
        {
            var updated = await _unitOfWork.IdempotencyKeys.TryUpdateResponseAsync(
                reservationId.Value,
                StatusCodes.Status200OK,
                body,
                cancellationToken);
            if (!updated)
            {
                _logger.LogWarning("Idempotency response could not be stored for export job {JobId}.", jobId);
            }
        }

        return new ExportJobEnqueueResult
        {
            StatusCode = StatusCodes.Status200OK,
            ResponseBody = body,
        };
    }

    public async Task<ExportStatusDto?> GetStatusAsync(
        string jobId,
        string userId,
        CancellationToken cancellationToken = default)
    {
        var job = await GetAccessibleJobAsync(jobId, userId, cancellationToken);
        if (job == null)
        {
            return null;
        }

        var now = DateTime.Now;
        if (job.expires_date != null && job.expires_date <= now)
        {
            return new ExportStatusDto
            {
                Ready = false,
                FileName = null,
                Message = "Export has expired.",
            };
        }

        if (job.status == Const.ExportJobStatus.COMPLETED)
        {
            return new ExportStatusDto
            {
                Ready = true,
                FileName = job.file_name,
                Message = "Export is ready.",
            };
        }

        if (job.status == Const.ExportJobStatus.FAILED)
        {
            return new ExportStatusDto
            {
                Ready = false,
                FileName = null,
                Message = "Export failed.",
            };
        }

        return new ExportStatusDto
        {
            Ready = false,
            FileName = null,
            Message = "Export is still processing.",
        };
    }

    public async Task<string?> GetDownloadableFileNameAsync(
        string jobId,
        string userId,
        CancellationToken cancellationToken = default)
    {
        var job = await GetAccessibleJobAsync(jobId, userId, cancellationToken);
        return IsDownloadable(job) ? job!.file_name : null;
    }

    public async Task<string?> GetDownloadableFileNameByFileNameAsync(
        string fileName,
        string userId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userId) || !IsSafeFileName(fileName))
        {
            return null;
        }

        var job = await _unitOfWork.ExportJobs.GetByFileNameAsync(fileName, cancellationToken);
        if (job == null || !await CanAccessAsync(job, userId, cancellationToken))
        {
            return null;
        }

        return IsDownloadable(job) ? job.file_name : null;
    }

    public Task<bool> TryMarkProcessingAsync(
        Guid jobId,
        CancellationToken cancellationToken = default)
        => _unitOfWork.ExportJobs.TryMarkProcessingAsync(jobId, DateTime.Now, cancellationToken);

    public Task MarkCompletedAsync(Guid jobId, CancellationToken cancellationToken = default)
        => _unitOfWork.ExportJobs.MarkCompletedAsync(jobId, cancellationToken);

    public Task MarkFailedAsync(Guid jobId, CancellationToken cancellationToken = default)
        => _unitOfWork.ExportJobs.MarkFailedAsync(jobId, cancellationToken);

    public async Task<int> CleanupExpiredAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.Now;
        var deleted = 0;

        for (var batch = 0; batch < 10; batch++)
        {
            var expired = await _unitOfWork.ExportJobs.GetExpiredAsync(now, 200, cancellationToken);
            if (expired.Count == 0)
            {
                break;
            }

            var removableIds = new List<Guid>();
            foreach (var job in expired)
            {
                if (TryDeleteExportFile(job.file_name))
                {
                    removableIds.Add(job.id);
                }
            }

            if (removableIds.Count == 0)
            {
                break;
            }

            deleted += await _unitOfWork.ExportJobs.DeleteByIdsAsync(removableIds, cancellationToken);
            if (expired.Count < 200)
            {
                break;
            }
        }

        await _unitOfWork.IdempotencyKeys.DeleteExpiredAsync(now, cancellationToken);
        return deleted;
    }

    private async Task<ExportJobEnqueueResult> ReplayOrWaitAsync(
        tb_idempotency_key existing,
        string requestHash,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(existing.request_hash, Truncate(requestHash, 128), StringComparison.Ordinal))
        {
            return ErrorResult(
                StatusCodes.Status409Conflict,
                "Idempotency-Key was already used with a different request.");
        }

        if (!string.IsNullOrEmpty(existing.response_body))
        {
            return ReplayResult(existing);
        }

        for (var attempt = 0; attempt < 20; attempt++)
        {
            await Task.Delay(100, cancellationToken);
            var updated = await _unitOfWork.IdempotencyKeys.GetAsync(
                existing.user_id,
                existing.method,
                existing.path,
                existing.key,
                cancellationToken);
            if (updated == null)
            {
                break;
            }

            if (!string.IsNullOrEmpty(updated.response_body))
            {
                return ReplayResult(updated);
            }
        }

        return ErrorResult(
            StatusCodes.Status409Conflict,
            "An export request with this Idempotency-Key is still being processed.");
    }

    private static ExportJobEnqueueResult ReplayResult(tb_idempotency_key row)
        => new()
        {
            StatusCode = row.status_code > 0 ? row.status_code : StatusCodes.Status200OK,
            ResponseBody = row.response_body ?? string.Empty,
            Replayed = true,
        };

    private async Task<tb_export_job?> GetAccessibleJobAsync(
        string jobId,
        string userId,
        CancellationToken cancellationToken)
    {
        if (!TryParseJobId(jobId, out var id) || string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        var job = await _unitOfWork.ExportJobs.GetByIdAsync(id, cancellationToken);
        if (job == null || !await CanAccessAsync(job, userId, cancellationToken))
        {
            return null;
        }

        return job;
    }

    private async Task<bool> CanAccessAsync(
        tb_export_job job,
        string userId,
        CancellationToken cancellationToken)
    {
        if (string.Equals(job.user_id, userId, StringComparison.Ordinal))
        {
            return true;
        }

        return await _permissions.IsSuperAdminAsync(userId, cancellationToken);
    }

    private bool IsDownloadable(tb_export_job? job)
        => job != null
           && job.status == Const.ExportJobStatus.COMPLETED
           && (job.expires_date == null || job.expires_date > DateTime.Now)
           && IsSafeFileName(job.file_name);

    private bool TryDeleteExportFile(string? fileName)
    {
        if (!IsSafeFileName(fileName))
        {
            return true;
        }

        var exportsPath = Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "exports"));
        var filePath = Path.GetFullPath(Path.Combine(exportsPath, fileName!));
        if (!filePath.StartsWith(exportsPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not delete expired export file {FileName}.", fileName);
            return false;
        }
    }

    private static bool TryParseJobId(string? jobId, out Guid id)
    {
        id = Guid.Empty;
        return !string.IsNullOrWhiteSpace(jobId) && Guid.TryParse(jobId, out id);
    }

    private static bool IsSafeFileName(string? fileName)
        => !string.IsNullOrWhiteSpace(fileName)
           && fileName.Length <= 260
           && SafeFileName.IsMatch(fileName)
           && !fileName.Contains("..", StringComparison.Ordinal);

    private static ExportJobEnqueueResult ErrorResult(int statusCode, string message)
    {
        var response = new ApiResponse<ExportQueueResultDto>
        {
            Success = false,
            Message = message,
            Code = Const.ERROR_CODE,
            Errors = new List<ApiError>
            {
                new() { Field = string.Empty, Message = message },
            },
        };

        return new ExportJobEnqueueResult
        {
            StatusCode = statusCode,
            ResponseBody = JsonSerializer.Serialize(response, JsonOptions),
        };
    }

    private static string Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Length <= maxLength ? value : value[..maxLength];
}

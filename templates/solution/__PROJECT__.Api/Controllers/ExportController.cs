using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Hangfire;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using __PROJECT__.Api.Authorization;
using __PROJECT__.Api.Helpers;
using __PROJECT__.Api.Services;
using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.Dynamic;
using __PROJECT__.Application.DTOs.Export;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ExportController : ControllerBase
{
    private const string IdempotencyHeader = "Idempotency-Key";
    private static readonly Regex SafeFileName = new(@"^[A-Za-z0-9_.-]+$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IBackgroundJobClient _jobs;
    private readonly IWebHostEnvironment _environment;
    private readonly IPermissionService _permissions;
    private readonly IExportJobService _exportJobs;

    public ExportController(
        IBackgroundJobClient jobs,
        IWebHostEnvironment environment,
        IPermissionService permissions,
        IExportJobService exportJobs)
    {
        _jobs = jobs;
        _environment = environment;
        _permissions = permissions;
        _exportJobs = exportJobs;
    }

    [HttpPost("users")]
    [RequireMenuAccess(PermissionAction.Export, "MNT-USER-LST")]
    public Task<IActionResult> QueueUsers([FromBody] DataTableRequestDto request)
        => EnqueueAsync(
            "USERS",
            "users_{0}.xlsx",
            request,
            (userId, jobId, fileName) =>
            {
                _jobs.Enqueue<ManagementExportJob>(job =>
                    job.ExportUsersAsync(request.SearchTerm, userId, jobId, fileName));
                return Task.CompletedTask;
            });

    [HttpPost("groups")]
    [RequireMenuAccess(PermissionAction.Export, "MNT-GRP-LST")]
    public Task<IActionResult> QueueGroups([FromBody] DataTableRequestDto request)
        => EnqueueAsync(
            "GROUPS",
            "groups_{0}.xlsx",
            request,
            (userId, jobId, fileName) =>
            {
                _jobs.Enqueue<ManagementExportJob>(job =>
                    job.ExportGroupsAsync(request.SearchTerm, userId, jobId, fileName));
                return Task.CompletedTask;
            });

    [HttpPost("roles")]
    [RequireMenuAccess(PermissionAction.Export, "MNT-ROLE-LST")]
    public Task<IActionResult> QueueRoles([FromBody] DataTableRequestDto request)
        => EnqueueAsync(
            "ROLES",
            "roles_{0}.xlsx",
            request,
            (userId, jobId, fileName) =>
            {
                _jobs.Enqueue<ManagementExportJob>(job =>
                    job.ExportRolesAsync(request.SearchTerm, userId, jobId, fileName));
                return Task.CompletedTask;
            });

    [HttpPost("menus")]
    [RequireMenuAccess(PermissionAction.Export, "MNT-MENU-LST")]
    public Task<IActionResult> QueueMenus([FromBody] DataTableRequestDto request)
        => EnqueueAsync(
            "MENUS",
            "menus_{0}.xlsx",
            request,
            (userId, jobId, fileName) =>
            {
                _jobs.Enqueue<ManagementExportJob>(job =>
                    job.ExportMenusAsync(request.SearchTerm, userId, jobId, fileName));
                return Task.CompletedTask;
            });

    [HttpPost("parameters/{tableName}")]
    [RequireMenuAccess(PermissionAction.Export, "MNT-PARAM-MKR")]
    public Task<IActionResult> QueueParameters(string tableName, [FromBody] DataTableRequestDto request)
        => EnqueueAsync(
            "PARAMETERS",
            "parameters_{0}.xlsx",
            request,
            (userId, jobId, fileName) =>
            {
                _jobs.Enqueue<ManagementExportJob>(job =>
                    job.ExportParametersAsync(tableName, request.SearchTerm, userId, jobId, fileName));
                return Task.CompletedTask;
            });

    [HttpGet("status/{jobId}")]
    public async Task<IActionResult> GetExportStatus(string jobId)
    {
        var userId = CurrentUserId();
        if (string.IsNullOrWhiteSpace(userId))
        {
            return UnauthorizedEnvelope();
        }

        var status = await _exportJobs.GetStatusAsync(jobId, userId);
        return status == null
            ? NotFound(ApiResponseFactory.NotFound<ExportStatusDto>("Export job not found."))
            : Ok(ApiResponseFactory.Success(status, status.Message));
    }

    [HttpGet("download-export/{jobId}")]
    public async Task<IActionResult> DownloadExport(string jobId)
    {
        var userId = CurrentUserId();
        if (string.IsNullOrWhiteSpace(userId))
        {
            return UnauthorizedEnvelope();
        }

        var fileName = await _exportJobs.GetDownloadableFileNameAsync(jobId, userId);
        return fileName == null
            ? NotFound(ApiResponseFactory.NotFound<string>("Export file not found or expired."))
            : BuildFileResult(fileName);
    }

    [HttpPost("report/{reportId}")]
    public async Task<IActionResult> QueueReport(string reportId, [FromBody] DynamicLoadRequestDto request)
    {
        if (!await _permissions.HasReportAccessAsync(reportId, PermissionAction.Export))
        {
            return ForbiddenEnvelope("You do not have access to export this report.");
        }

        return await EnqueueAsync(
            "REPORT_XLSX",
            $"report_{Sanitize(reportId)}_{{0}}.xlsx",
            request,
            (userId, jobId, fileName) =>
            {
                _jobs.Enqueue<ExcelExportJob>(job =>
                    job.ExportReportAsync(reportId, request, userId, jobId, fileName));
                return Task.CompletedTask;
            });
    }

    [HttpPost("screen/{screenId}")]
    public async Task<IActionResult> QueueScreen(string screenId, [FromBody] DynamicLoadRequestDto request)
    {
        if (!await _permissions.HasScreenAccessAsync(screenId, PermissionAction.Export))
        {
            return ForbiddenEnvelope("You do not have access to export this screen.");
        }

        return await EnqueueAsync(
            "SCREEN_XLSX",
            $"screen_{Sanitize(screenId)}_{{0}}.xlsx",
            request,
            (userId, jobId, fileName) =>
            {
                _jobs.Enqueue<ExcelExportJob>(job =>
                    job.ExportScreenAsync(screenId, request, userId, jobId, fileName));
                return Task.CompletedTask;
            });
    }

    [HttpPost("pdf/report/{reportId}")]
    public async Task<IActionResult> QueuePdfReport(string reportId, [FromBody] DynamicLoadRequestDto request)
    {
        if (!await _permissions.HasReportAccessAsync(reportId, PermissionAction.Export))
        {
            return ForbiddenEnvelope("You do not have access to export this report.");
        }

        return await EnqueueAsync(
            "REPORT_PDF",
            $"report_{Sanitize(reportId)}_{{0}}.pdf",
            request,
            (userId, jobId, fileName) =>
            {
                _jobs.Enqueue<PdfExportJob>(job =>
                    job.ExportReportAsync(reportId, request, userId, jobId, fileName));
                return Task.CompletedTask;
            });
    }

    [HttpPost("pdf/screen/{screenId}")]
    public async Task<IActionResult> QueuePdfScreen(string screenId, [FromBody] DynamicLoadRequestDto request)
    {
        if (!await _permissions.HasScreenAccessAsync(screenId, PermissionAction.Export))
        {
            return ForbiddenEnvelope("You do not have access to export this screen.");
        }

        return await EnqueueAsync(
            "SCREEN_PDF",
            $"screen_{Sanitize(screenId)}_{{0}}.pdf",
            request,
            (userId, jobId, fileName) =>
            {
                _jobs.Enqueue<PdfExportJob>(job =>
                    job.ExportScreenAsync(screenId, request, userId, jobId, fileName));
                return Task.CompletedTask;
            });
    }

    [HttpGet("download/{fileName}")]
    public async Task<IActionResult> Download(string fileName)
    {
        if (!IsSafeFileName(fileName)
            || Path.GetExtension(fileName).ToLowerInvariant() is not (".xlsx" or ".pdf"))
        {
            return BadRequest(ApiResponseFactory.Error<string>("Invalid file name."));
        }

        var userId = CurrentUserId();
        if (string.IsNullOrWhiteSpace(userId))
        {
            return UnauthorizedEnvelope();
        }

        var allowedFileName = await _exportJobs.GetDownloadableFileNameByFileNameAsync(fileName, userId);
        return allowedFileName == null
            ? NotFound(ApiResponseFactory.NotFound<string>("Export file not found or expired."))
            : BuildFileResult(allowedFileName);
    }

    private async Task<IActionResult> EnqueueAsync(
        string jobType,
        string fileNamePattern,
        object payload,
        Func<string, Guid, string, Task> enqueue)
    {
        var userId = CurrentUserId();
        if (string.IsNullOrWhiteSpace(userId))
        {
            return UnauthorizedEnvelope();
        }

        var (idempotencyKey, keyError) = ReadIdempotencyKey();
        if (keyError != null)
        {
            return BadRequest(ApiResponseFactory.Error<ExportQueueResultDto>(keyError));
        }

        var request = new ExportJobEnqueueRequest
        {
            UserId = userId,
            JobType = jobType,
            FileNamePattern = fileNamePattern,
            Method = HttpMethods.Post,
            Path = Request.Path.Value ?? string.Empty,
            RequestHash = ComputeRequestHash(payload),
            IdempotencyKey = idempotencyKey,
        };

        var result = await _exportJobs.EnqueueAsync(request, enqueue);
        return new ContentResult
        {
            StatusCode = result.StatusCode,
            Content = result.ResponseBody,
            ContentType = "application/json; charset=utf-8",
        };
    }

    private IActionResult BuildFileResult(string fileName)
    {
        if (!IsSafeFileName(fileName))
        {
            return NotFound(ApiResponseFactory.NotFound<string>("Export file not found or expired."));
        }

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension is not (".xlsx" or ".pdf"))
        {
            return NotFound(ApiResponseFactory.NotFound<string>("Export file not found or expired."));
        }

        var exportsPath = Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "exports"));
        var filePath = Path.GetFullPath(Path.Combine(exportsPath, fileName));
        if (!filePath.StartsWith(exportsPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return NotFound(ApiResponseFactory.NotFound<string>("Export file not found or expired."));
        }

        if (!System.IO.File.Exists(filePath))
        {
            return NotFound(ApiResponseFactory.NotFound<string>("Export file not found or expired."));
        }

        var contentType = extension == ".pdf"
            ? "application/pdf"
            : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        return PhysicalFile(filePath, contentType, fileName);
    }

    private string? CurrentUserId()
        => User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    private (string? Key, string? Error) ReadIdempotencyKey()
    {
        var raw = Request.Headers[IdempotencyHeader].ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null);
        }

        var key = raw.Trim();
        if (key.Length > 128)
        {
            return (null, "Idempotency-Key must be 128 characters or fewer.");
        }

        if (key.Any(char.IsControl))
        {
            return (null, "Idempotency-Key contains invalid characters.");
        }

        return (key, null);
    }

    private static string ComputeRequestHash(object payload)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(hash);
    }

    private static string Sanitize(string value)
    {
        var sanitized = new string(value.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            sanitized = "export";
        }

        return sanitized.Length > 80 ? sanitized[..80] : sanitized;
    }

    private static bool IsSafeFileName(string? fileName)
        => !string.IsNullOrWhiteSpace(fileName)
           && fileName.Length <= 260
           && SafeFileName.IsMatch(fileName)
           && !fileName.Contains("..", StringComparison.Ordinal);

    private IActionResult ForbiddenEnvelope(string message)
        => StatusCode(StatusCodes.Status403Forbidden, ApiResponseFactory.Error<string>(message));

    private IActionResult UnauthorizedEnvelope()
        => Unauthorized(ApiResponseFactory.Error<string>("Authentication required."));
}

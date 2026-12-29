using System.Text;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using __PROJECT__.Api.Helpers;
using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.Dynamic;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DynamicController : ControllerBase
{
    private const string IdempotencyHeader = "Idempotency-Key";
    private const long MaxImportFileBytes = 10 * 1024 * 1024;

    private readonly IDynamicEngineService _dynamicService;
    private readonly IErrorLogService _errorLog;
    private readonly IPermissionService _permissions;

    public DynamicController(
        IDynamicEngineService dynamicService,
        IErrorLogService errorLog,
        IPermissionService permissions)
    {
        _dynamicService = dynamicService;
        _errorLog = errorLog;
        _permissions = permissions;
    }

    [HttpGet("screen/{screenId}")]
    public async Task<IActionResult> GetScreen(string screenId, CancellationToken cancellationToken)
    {
        if (!await _dynamicService.CanAccessScreenAsync(screenId, cancellationToken))
        {
            return Forbid();
        }

        var screen = await _dynamicService.GetScreenAsync(screenId, cancellationToken);
        return screen == null
            ? NotFound(ApiResponseFactory.NotFound<DynamicScreenDto>("Screen not found."))
            : Ok(ApiResponseFactory.Success(screen, "Screen retrieved successfully"));
    }

    [HttpPost("screen/{screenId}/load")]
    public async Task<IActionResult> LoadScreen(string screenId, [FromBody] DynamicLoadRequestDto request, CancellationToken cancellationToken)
    {
        if (!await _dynamicService.CanAccessScreenAsync(screenId, cancellationToken))
        {
            return Forbid();
        }

        try
        {
            var result = await _dynamicService.LoadScreenAsync(screenId, request, cancellationToken);
            return Ok(ApiResponseFactory.Success(result, "Screen loaded successfully"));
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Dynamic", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<DynamicLoadResultDto>("Invalid dynamic request."));
        }
    }

    [HttpGet("screen/{screenId}/options/{fieldId}")]
    public async Task<IActionResult> GetOptions(string screenId, string fieldId, CancellationToken cancellationToken)
    {
        if (!await _dynamicService.CanAccessScreenAsync(screenId, cancellationToken))
        {
            return Forbid();
        }

        try
        {
            var options = await _dynamicService.GetOptionsAsync(screenId, fieldId, cancellationToken);
            return Ok(ApiResponseFactory.Success(options, "Options retrieved successfully"));
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Dynamic", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<List<DynamicOptionDto>>("Invalid dynamic request."));
        }
    }

    [HttpGet("screen/{screenId}/child/detail")]
    public async Task<IActionResult> GetChildDetail(string screenId, [FromQuery] string key, CancellationToken cancellationToken)
    {
        if (!await _permissions.HasScreenAccessAsync(screenId, PermissionAction.ViewDetail))
        {
            return Forbid();
        }

        try
        {
            var row = await _dynamicService.GetChildDetailAsync(screenId, key, cancellationToken);
            return row == null
                ? NotFound(ApiResponseFactory.NotFound<Dictionary<string, object?>>("Data not found."))
                : Ok(ApiResponseFactory.Success(row, "Data retrieved successfully"));
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Dynamic", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<Dictionary<string, object?>>("Invalid dynamic request."));
        }
    }

    [HttpPost("screen/{screenId}/child/save")]
    public async Task<IActionResult> SaveChild(string screenId, [FromBody] DynamicMutationRequestDto request, CancellationToken cancellationToken)
    {
        if (!await _permissions.HasScreenAccessAsync(screenId, PermissionAction.AddEdit))
        {
            return Forbid();
        }

        var (idempotencyKey, keyError) = ReadIdempotencyKey();
        if (keyError != null)
        {
            return BadRequest(ApiResponseFactory.Error<BaseGeneralResponse>(keyError));
        }

        return ToActionResult(await _dynamicService.SaveChildAsync(screenId, request, idempotencyKey, cancellationToken));
    }

    [HttpPost("screen/{screenId}/process")]
    public async Task<IActionResult> Process(string screenId, [FromBody] DynamicMutationRequestDto request, CancellationToken cancellationToken)
    {
        if (!await _permissions.HasScreenAccessAsync(screenId, PermissionAction.AddEdit))
        {
            return Forbid();
        }

        var (idempotencyKey, keyError) = ReadIdempotencyKey();
        if (keyError != null)
        {
            return BadRequest(ApiResponseFactory.Error<BaseGeneralResponse>(keyError));
        }

        return ToActionResult(await _dynamicService.ProcessAsync(screenId, request, idempotencyKey, cancellationToken));
    }

    [HttpPost("screen/{screenId}/import-excel")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> ImportExcel(string screenId, IFormFile file, CancellationToken cancellationToken)
    {
        if (!await _permissions.HasScreenAccessAsync(screenId, PermissionAction.Import))
        {
            return Forbid();
        }

        if (file == null || file.Length == 0)
        {
            return BadRequest(ApiResponseFactory.Error<string>("Excel file is required."));
        }

        if (file.Length > MaxImportFileBytes)
        {
            return BadRequest(ApiResponseFactory.Error<BaseGeneralResponse>("File size exceeds the 10MB limit."));
        }

        var (idempotencyKey, keyError) = ReadIdempotencyKey();
        if (keyError != null)
        {
            return BadRequest(ApiResponseFactory.Error<BaseGeneralResponse>(keyError));
        }

        await using var stream = file.OpenReadStream();
        return ToActionResult(await _dynamicService.ImportExcelAsync(screenId, stream, file.FileName, idempotencyKey, cancellationToken));
    }

    [HttpPost("screen/{screenId}/delete")]
    public async Task<IActionResult> Delete(string screenId, [FromBody] DynamicMutationRequestDto request, CancellationToken cancellationToken)
    {
        if (!await _permissions.HasScreenAccessAsync(screenId, PermissionAction.Delete))
        {
            return Forbid();
        }

        var (idempotencyKey, keyError) = ReadIdempotencyKey();
        if (keyError != null)
        {
            return BadRequest(ApiResponseFactory.Error<BaseGeneralResponse>(keyError));
        }

        return ToActionResult(await _dynamicService.DeleteAsync(screenId, request, idempotencyKey, cancellationToken));
    }

    [HttpGet("screen/{screenId}/export-txt")]
    public async Task<IActionResult> ExportTxt(string screenId, [FromQuery] string? searchTerm, [FromQuery] string? sortColumn, [FromQuery] string? sortDirection, CancellationToken cancellationToken)
    {
        if (!await _permissions.HasScreenAccessAsync(screenId, PermissionAction.Export))
        {
            return Forbid();
        }

        try
        {
            var result = await _dynamicService.ExportTxtAsync(screenId, new DynamicLoadRequestDto
            {
                SearchTerm = searchTerm,
                SortColumn = sortColumn,
                SortDirection = sortDirection,
            }, cancellationToken);
            return File(Encoding.UTF8.GetBytes(result.Content), "text/plain; charset=utf-8", result.FileName);
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Dynamic", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<string>("Invalid dynamic request."));
        }
    }

    [HttpGet("report/{reportId}")]
    public async Task<IActionResult> GetReport(string reportId, CancellationToken cancellationToken)
    {
        if (!await _permissions.HasReportAccessAsync(reportId, PermissionAction.Load))
        {
            return Forbid();
        }

        var report = await _dynamicService.GetReportAsync(reportId, cancellationToken);
        return report == null
            ? NotFound(ApiResponseFactory.NotFound<DynamicReportDto>("Report not found."))
            : Ok(ApiResponseFactory.Success(report, "Report retrieved successfully"));
    }

    [HttpPost("report/{reportId}/load")]
    public async Task<IActionResult> LoadReport(string reportId, [FromBody] DynamicLoadRequestDto request, CancellationToken cancellationToken)
    {
        if (!await _permissions.HasReportAccessAsync(reportId, PermissionAction.Load))
        {
            return Forbid();
        }

        try
        {
            var result = await _dynamicService.LoadReportAsync(reportId, request, cancellationToken);
            return Ok(ApiResponseFactory.Success(result, "Report loaded successfully"));
        }
        catch (UnauthorizedAccessException ex)
        {
            await _errorLog.LogAsync("Dynamic", "ERROR", ex);
            return StatusCode(StatusCodes.Status403Forbidden, ApiResponseFactory.Error<DynamicLoadResultDto>("Access denied."));
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Dynamic", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<DynamicLoadResultDto>("Invalid dynamic request."));
        }
    }

    private (string? Key, string? Error) ReadIdempotencyKey()
    {
        var raw = Request.Headers[IdempotencyHeader].ToString();
        return IdempotencyFingerprint.TryNormalizeKey(raw, out var key, out var error)
            ? (key, null)
            : (null, error);
    }

    private IActionResult ToActionResult(BaseGeneralResponse result)
    {
        var response = ApiResponseFactory.FromResult(result);
        return result.Success ? Ok(response) : BadRequest(response);
    }
}

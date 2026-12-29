using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using __PROJECT__.Api.Authorization;
using __PROJECT__.Api.Filters;
using __PROJECT__.Api.Helpers;
using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.DTOs.Parameter;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ParameterController : ControllerBase
{
    private readonly IParameterEngineService _parameterService;
    private readonly IErrorLogService _errorLog;

    public ParameterController(IParameterEngineService parameterService, IErrorLogService errorLog)
    {
        _parameterService = parameterService;
        _errorLog = errorLog;
    }

    [HttpGet("systems")]
    [HttpGet("cards")]
    [RequireMenuAccess(PermissionAction.Load, "MNT-PARAM-MKR", "MNT-PARAM-APR")]
    public async Task<IActionResult> GetSystems(CancellationToken cancellationToken)
    {
        var cards = await _parameterService.GetCardsAsync(cancellationToken);
        return Ok(ApiResponseFactory.Success(cards, "Parameter systems retrieved successfully"));
    }

    [HttpGet("{tableName}/fields")]
    [HttpGet("fields/{tableName}")]
    [RequireMenuAccess(PermissionAction.Load, "MNT-PARAM-MKR", "MNT-PARAM-APR")]
    public async Task<IActionResult> GetFields(string tableName, CancellationToken cancellationToken)
    {
        try
        {
            var fields = await _parameterService.GetFieldsAsync(tableName, cancellationToken);
            return Ok(ApiResponseFactory.Success(fields, "Parameter fields retrieved successfully"));
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Parameter", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<List<ParameterFieldDto>>("Invalid parameter request."));
        }
    }

    [HttpGet("{tableName}/options")]
    [RequireMenuAccess(PermissionAction.Load, "MNT-PARAM-MKR", "MNT-PARAM-APR")]
    public async Task<IActionResult> GetOptions(string tableName, CancellationToken cancellationToken)
    {
        try
        {
            var options = await _parameterService.GetOptionsAsync(tableName, cancellationToken);
            return Ok(ApiResponseFactory.Success(options, "Parameter options retrieved successfully"));
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Parameter", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<Dictionary<string, List<DropdownItemDto>>>("Invalid parameter request."));
        }
    }

    [HttpPost("approval-list/{tableName}")]
    [RequireMenuAccess(PermissionAction.Load, "MNT-PARAM-APR")]
    public async Task<IActionResult> GetApprovalRows(string tableName, [FromBody] DataTableRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _parameterService.GetApprovalRowsAsync(tableName, request, cancellationToken);
            return Ok(ApiResponseFactory.Page(result.Data, request, result.TotalCount, "Parameter approvals retrieved successfully"));
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Parameter", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<PaginatedResponse<ParameterApprovalRowDto>>("Invalid parameter request."));
        }
    }

    [HttpPost("{tableName}/list")]
    [RequireMenuAccess(PermissionAction.Load, "MNT-PARAM-MKR", "MNT-PARAM-APR")]
    public async Task<IActionResult> GetList(string tableName, [FromBody] DataTableRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _parameterService.GetListAsync(tableName, request, cancellationToken);
            return Ok(new ParameterListResponseDto
            {
                Success = true,
                Message = "Parameters retrieved successfully",
                Code = Const.SUCCESS_CODE,
                Data = result.Rows,
                Fields = result.Fields,
                KeyField = result.KeyField,
                Pagination = new PaginationInfo
                {
                    PageNumber = request.PageNumber,
                    PageSize = request.PageSize,
                    TotalCount = result.TotalCount,
                },
            });
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Parameter", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<ParameterListResponseDto>("Invalid parameter request."));
        }
    }

    [HttpGet("{tableName}/detail")]
    [RequireMenuAccess(PermissionAction.ViewDetail, "MNT-PARAM-MKR", "MNT-PARAM-APR")]
    public async Task<IActionResult> GetDetail(string tableName, [FromQuery] string? key, CancellationToken cancellationToken)
    {
        try
        {
            var row = await _parameterService.GetAsync(tableName, key, cancellationToken);
            if (row == null)
            {
                return NotFound(ApiResponseFactory.NotFound<Dictionary<string, string>>("Parameter not found."));
            }

            if (row.TryGetValue("__row_version", out var rowVersion))
            {
                var etag = RowVersionToken.FormatETag(rowVersion);
                if (etag != null)
                {
                    Response.Headers.ETag = etag;
                }
            }

            return Ok(ApiResponseFactory.Success(row, "Parameter retrieved successfully"));
        }
        catch (InvalidOperationException ex)
        {
            await _errorLog.LogAsync("Parameter", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<Dictionary<string, string>>("Invalid parameter request."));
        }
    }

    [HttpPost("save")]
    [RequireMenuAccess(PermissionAction.AddEdit, "MNT-PARAM-MKR")]
    [Idempotent]
    public async Task<IActionResult> Save([FromBody] ParameterSaveRequestDto request, CancellationToken cancellationToken)
    {
        var ifMatch = RowVersionToken.FromIfMatch(Request.Headers.IfMatch.ToString());
        if (ifMatch != null)
        {
            request.RowVersion = ifMatch;
        }

        return ToActionResult(await _parameterService.SaveAsync(request, cancellationToken));
    }

    [HttpDelete("{tableName}")]
    [RequireMenuAccess(PermissionAction.Delete, "MNT-PARAM-MKR")]
    [Idempotent]
    public async Task<IActionResult> Delete(string tableName, [FromQuery] string? key, CancellationToken cancellationToken)
        => ToActionResult(await _parameterService.DeleteAsync(tableName, key, cancellationToken));

    [HttpPost("pending/list")]
    [RequireMenuAccess(PermissionAction.Load, "MNT-PARAM-APR")]
    public async Task<IActionResult> GetPending([FromBody] ParameterPendingRequestDto request, CancellationToken cancellationToken)
    {
        var result = await _parameterService.GetPendingAsync(request, cancellationToken);
        var pageRequest = new DataTableRequestDto
        {
            PageNumber = request.PageNumber,
            PageSize = request.PageSize,
            SearchTerm = request.SearchTerm,
            SortColumn = request.SortColumn,
            SortDirection = request.SortDirection,
        };
        return Ok(ApiResponseFactory.Page(result.Data, pageRequest, result.TotalCount, "Pending parameters retrieved successfully"));
    }

    [HttpPost("pending/{id:guid}/approve")]
    [RequireMenuAccess(PermissionAction.Approve, "MNT-PARAM-APR")]
    [Idempotent]
    public async Task<IActionResult> Approve(Guid id, CancellationToken cancellationToken)
        => ToActionResult(await _parameterService.ApproveAsync(id, cancellationToken));

    [HttpPost("pending/{id:guid}/reject")]
    [RequireMenuAccess(PermissionAction.Reject, "MNT-PARAM-APR")]
    [Idempotent]
    public async Task<IActionResult> Reject(Guid id, CancellationToken cancellationToken)
        => ToActionResult(await _parameterService.RejectAsync(id, cancellationToken));

    private IActionResult ToActionResult(BaseGeneralResponse result)
    {
        var response = ApiResponseFactory.FromResult(result);
        return result.Success ? Ok(response) : BadRequest(response);
    }
}

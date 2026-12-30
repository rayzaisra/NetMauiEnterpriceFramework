using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using __PROJECT__.Api.Authorization;
using __PROJECT__.Api.Filters;
using __PROJECT__.Api.Helpers;
using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.DTOs.Auth;
using __PROJECT__.Application.DTOs.User;
using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class UserController : ControllerBase
{
    private readonly IUserManagementService _userService;
    private readonly IAdminOneTimeLinkService _oneTimeLinkService;
    private readonly IPermissionService _permissionService;

    public UserController(IUserManagementService userService, IAdminOneTimeLinkService oneTimeLinkService, IPermissionService permissionService)
    {
        _userService = userService;
        _oneTimeLinkService = oneTimeLinkService;
        _permissionService = permissionService;
    }

    [HttpPost("list")]
    [RequireMenuAccess(PermissionAction.Load, "MNT-USER-LST")]
    public async Task<IActionResult> GetList([FromBody] DataTableRequestDto request)
    {
        var result = await _userService.GetListAsync(request);
        return Ok(ApiResponseFactory.Page(result.Data, request, result.TotalCount, "Users retrieved successfully"));
    }

    [HttpPost("list-user-flag")]
    [RequireMenuAccess(PermissionAction.Load, "MNT-USER-FLAG")]
    public async Task<IActionResult> GetUserFlagList([FromBody] DataTableRequestDto request)
    {
        var result = await _userService.GetUserFlagListAsync(request);
        return Ok(ApiResponseFactory.Page(result.Data, request, result.TotalCount, "Users retrieved successfully"));
    }

    [HttpGet("{userId}")]
    [RequireMenuAccess(PermissionAction.Load, "MNT-USER-LST")]
    public async Task<IActionResult> Get(string userId)
    {
        var user = await _userService.GetByIdAsync(userId);
        if (user == null)
        {
            return NotFound(ApiResponseFactory.NotFound<UserEditDto>("User not found."));
        }

        var etag = RowVersionToken.FormatETag(user.RowVersion);
        if (etag != null)
        {
            Response.Headers.ETag = etag;
        }

        return Ok(ApiResponseFactory.Success(user, "User retrieved successfully"));
    }

    [HttpPost]
    [RequireMenuAccess(PermissionAction.AddEdit, "MNT-USER-LST")]
    [Idempotent]
    public async Task<IActionResult> Create([FromBody] UserEditDto dto)
        => ToActionResult(await _userService.CreateAsync(dto));

    [HttpPut("{userId}")]
    [RequireMenuAccess(PermissionAction.AddEdit, "MNT-USER-LST")]
    [Idempotent]
    public async Task<IActionResult> Update(string userId, [FromBody] UserEditDto dto)
    {
        var ifMatch = RowVersionToken.FromIfMatch(Request.Headers.IfMatch.ToString());
        if (ifMatch != null)
        {
            dto.RowVersion = ifMatch;
        }

        return ToActionResult(await _userService.UpdateAsync(userId, dto));
    }

    [HttpDelete("{userId}")]
    [RequireMenuAccess(PermissionAction.Delete, "MNT-USER-LST")]
    [Idempotent]
    public async Task<IActionResult> Delete(string userId)
        => ToActionResult(await _userService.DeleteAsync(userId));

    [HttpPost("unlock")]
    [RequireMenuAccess(PermissionAction.Unlock, "MNT-USER-FLAG")]
    [Idempotent]
    public async Task<IActionResult> Unlock([FromBody] UserActionDto dto)
        => ToActionResult(await _userService.UnlockAsync(dto.UserId));

    [HttpPost("reset-password")]
    [RequireMenuAccess(PermissionAction.ResetPassword, "MNT-USER-FLAG")]
    [RequirePasskeyStepUp("user.reset_password")]
    [Idempotent]
    public async Task<IActionResult> ResetPassword([FromBody] UserActionDto dto)
        => ToActionResult(await _userService.ResetPasswordAsync(dto.UserId, dto.NewPassword ?? string.Empty));

    [HttpPost("{userId}/one-time-link")]
    [RequireMenuAccess(PermissionAction.ResetPassword, "MNT-USER-FLAG")]
    [RequirePasskeyStepUp("user.one_time_link")]
    [Idempotent]
    public async Task<IActionResult> GenerateOneTimeLink(string userId, [FromBody] GenerateOneTimeLinkRequestDto request, CancellationToken cancellationToken)
    {
        var actorId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "system";
        var purpose = (request.Purpose ?? string.Empty).Trim().ToUpperInvariant();
        if (purpose == "ACTIVATE")
        {
            var canAddEdit = await _permissionService.HasAccessAsync(PermissionAction.AddEdit, "MNT-USER-LST");
            if (!canAddEdit)
            {
                return Forbid();
            }
        }

        var result = await _oneTimeLinkService.GenerateAsync(
            actorId,
            userId,
            purpose,
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            ResolveWebBaseUrl(),
            cancellationToken);
        return Ok(result);
    }

    private string? ResolveWebBaseUrl()
    {
        var origin = Request.Headers.Origin.ToString();
        if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            return $"{uri.Scheme}://{uri.Authority}";
        }

        var referer = Request.Headers.Referer.ToString();
        if (Uri.TryCreate(referer, UriKind.Absolute, out var refUri))
        {
            return $"{refUri.Scheme}://{refUri.Authority}";
        }

        return null;
    }

    private IActionResult ToActionResult(BaseGeneralResponse result)
    {
        var response = ApiResponseFactory.FromResult(result);
        return result.Success ? Ok(response) : BadRequest(response);
    }
}

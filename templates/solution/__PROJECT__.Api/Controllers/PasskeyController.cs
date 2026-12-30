using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using __PROJECT__.Api.Helpers;
using __PROJECT__.Application.DTOs.Auth;
using __PROJECT__.Application.Exceptions;
using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "00")]
public class PasskeyController : ControllerBase
{
    private readonly IPasskeyService _passkeyService;

    public PasskeyController(IPasskeyService passkeyService)
    {
        _passkeyService = passkeyService;
    }

    [HttpPost("register/options")]
    public async Task<IActionResult> RegisterOptions(CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId == null) return Unauthorized();
        return await ExecuteAsync(async () =>
        {
            var result = await _passkeyService.GetRegisterOptionsAsync(userId, cancellationToken);
            return Ok(ApiResponseFactory.Success(result, "Passkey registration options generated."));
        });
    }

    [HttpPost("register/complete")]
    public async Task<IActionResult> RegisterComplete([FromBody] PasskeyRegisterCompleteRequestDto request, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId == null) return Unauthorized();
        return await ExecuteAsync(async () =>
        {
            var result = await _passkeyService.CompleteRegisterAsync(
                userId,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                request,
                cancellationToken);
            return Ok(ApiResponseFactory.Success(result, "Passkey registered."));
        });
    }

    [HttpGet("credentials")]
    public async Task<IActionResult> List([FromQuery] string? userId, CancellationToken cancellationToken)
    {
        var actorId = CurrentUserId();
        if (actorId == null) return Unauthorized();
        return await ExecuteAsync(async () =>
        {
            var result = await _passkeyService.ListCredentialsAsync(actorId, userId, cancellationToken);
            return Ok(ApiResponseFactory.Success(result, "Passkeys retrieved."));
        });
    }

    [HttpDelete("credentials/{id:long}")]
    public async Task<IActionResult> Revoke(long id, [FromBody] PasskeyRevokeRequestDto? request, CancellationToken cancellationToken)
    {
        var actorId = CurrentUserId();
        if (actorId == null) return Unauthorized();
        return await ExecuteAsync(async () =>
        {
            await _passkeyService.RevokeCredentialAsync(
                actorId,
                id,
                request?.Reason,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            return Ok(ApiResponseFactory.Success("Passkey revoked."));
        });
    }

    [HttpPost("step-up/options")]
    public async Task<IActionResult> StepUpOptions([FromBody] PasskeyStepUpOptionsRequestDto? request, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId == null) return Unauthorized();
        return await ExecuteAsync(async () =>
        {
            var result = await _passkeyService.GetStepUpOptionsAsync(
                userId,
                request ?? new PasskeyStepUpOptionsRequestDto(),
                cancellationToken);
            return Ok(ApiResponseFactory.Success(result, "Passkey step-up options generated."));
        });
    }

    [HttpPost("step-up/complete")]
    public async Task<IActionResult> StepUpComplete([FromBody] PasskeyStepUpCompleteRequestDto request, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId == null) return Unauthorized();
        return await ExecuteAsync(async () =>
        {
            var result = await _passkeyService.CompleteStepUpAsync(
                userId,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                request,
                cancellationToken);
            return Ok(ApiResponseFactory.Success(result, "Passkey step-up verified."));
        });
    }

    private async Task<IActionResult> ExecuteAsync(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (PasskeyValidationException ex)
        {
            return BadRequest(ApiResponseFactory.Error<string>(ex.PublicMessage));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(ApiResponseFactory.NotFound<string>(ex.Message));
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                ApiResponseFactory.Error<string>(ex.Message));
        }
        catch (InvalidOperationException)
        {
            return BadRequest(ApiResponseFactory.Error<string>("Passkey request could not be processed."));
        }
    }

    private string? CurrentUserId() => User.FindFirstValue(ClaimTypes.NameIdentifier);
}

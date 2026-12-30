using System.Security.Claims;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using __PROJECT__.Application.DTOs.Auth;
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
        var result = await _passkeyService.GetRegisterOptionsAsync(userId, cancellationToken);
        return Ok(result);
    }

    [HttpPost("register/complete")]
    public async Task<IActionResult> RegisterComplete([FromBody] PasskeyRegisterCompleteRequestDto request, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId == null) return Unauthorized();
        var result = await _passkeyService.CompleteRegisterAsync(userId, HttpContext.Connection.RemoteIpAddress?.ToString(), request, cancellationToken);
        return Ok(result);
    }

    [HttpGet("credentials")]
    public async Task<IActionResult> List([FromQuery] string? userId, CancellationToken cancellationToken)
    {
        var actorId = CurrentUserId();
        if (actorId == null) return Unauthorized();
        var result = await _passkeyService.ListCredentialsAsync(actorId, userId, cancellationToken);
        return Ok(result);
    }

    [HttpDelete("credentials/{id:long}")]
    public async Task<IActionResult> Revoke(long id, [FromBody] PasskeyRevokeRequestDto? request, CancellationToken cancellationToken)
    {
        var actorId = CurrentUserId();
        if (actorId == null) return Unauthorized();
        await _passkeyService.RevokeCredentialAsync(actorId, id, request?.Reason, HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken);
        return Ok(new { success = true });
    }

    [HttpPost("step-up/options")]
    public async Task<IActionResult> StepUpOptions([FromBody] PasskeyStepUpOptionsRequestDto? request, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId == null) return Unauthorized();
        var result = await _passkeyService.GetStepUpOptionsAsync(userId, request ?? new PasskeyStepUpOptionsRequestDto(), cancellationToken);
        return Ok(result);
    }

    [HttpPost("step-up/complete")]
    public async Task<IActionResult> StepUpComplete([FromBody] PasskeyStepUpCompleteRequestDto request, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId == null) return Unauthorized();
        var result = await _passkeyService.CompleteStepUpAsync(userId, HttpContext.Connection.RemoteIpAddress?.ToString(), request, cancellationToken);
        return Ok(result);
    }

    private string? CurrentUserId() => User.FindFirstValue(ClaimTypes.NameIdentifier);
}

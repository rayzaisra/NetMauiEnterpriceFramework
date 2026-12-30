using System.Security.Claims;

using Hangfire;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

using __PROJECT__.Api.Filters;
using __PROJECT__.Api.Helpers;
using __PROJECT__.Api.Services;
using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.Auth;
using __PROJECT__.Application.Exceptions;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Infrastructure.Services;

namespace __PROJECT__.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class AuthController : ControllerBase
{
    private const string ForgotPasswordResponseMessage =
        "If the account is registered, password reset instructions have been queued.";
    private const string EmailOutboxEnqueueCacheKey = "email-outbox-enqueue-debounce";

    private readonly IAuthService _authService;
    private readonly IPasswordResetService _passwordResetService;
    private readonly IAccountActivationService _accountActivationService;
    private readonly IBackgroundJobClient _backgroundJobs;
    private readonly IMemoryCache _memoryCache;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _environment;
    private readonly IErrorLogService _errorLog;
    private readonly BrowserIdentityContext _browserIdentity;

    public AuthController(
        IAuthService authService,
        IPasswordResetService passwordResetService,
        IAccountActivationService accountActivationService,
        IBackgroundJobClient backgroundJobs,
        IMemoryCache memoryCache,
        IConfiguration configuration,
        IWebHostEnvironment environment,
        IErrorLogService errorLog,
        BrowserIdentityContext browserIdentity)
    {
        _authService = authService;
        _passwordResetService = passwordResetService;
        _accountActivationService = accountActivationService;
        _backgroundJobs = backgroundJobs;
        _memoryCache = memoryCache;
        _configuration = configuration;
        _environment = environment;
        _errorLog = errorLog;
        _browserIdentity = browserIdentity;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequestDto request)
    {
        try
        {
            var response = await _authService.LoginAsync(request);
            if (response.Requires2Fa)
            {
                ScheduleEmailOutboxProcessing();
            }

            ApplyBrowserIdentity();
            return Ok(response);
        }
        catch (AuthenticationException ex)
        {
            await _errorLog.LogAsync("Auth", "ERROR", ex);
            ApplyBrowserIdentity();
            return Unauthorized(ApiResponseFactory.Error<string>(ex.PublicMessage));
        }
    }

    [HttpPost("2fa/verify")]
    [AllowAnonymous]
    [Idempotent]
    public async Task<IActionResult> VerifyTwoFactor([FromBody] VerifyTwoFactorRequestDto request)
    {
        try
        {
            var response = await _authService.VerifyTwoFactorAsync(request);
            ApplyBrowserIdentity();
            return Ok(response);
        }
        catch (AuthenticationException ex)
        {
            await _errorLog.LogAsync("Auth", "ERROR", ex);
            ApplyBrowserIdentity();
            return Unauthorized(ApiResponseFactory.Error<string>(ex.PublicMessage));
        }
    }

    [HttpPost("2fa/resend")]
    [AllowAnonymous]
    public async Task<IActionResult> ResendTwoFactor([FromBody] ResendTwoFactorRequestDto request)
    {
        try
        {
            var response = await _authService.ResendTwoFactorAsync(request);
            ScheduleEmailOutboxProcessing();
            ApplyBrowserIdentity();
            return Ok(response);
        }
        catch (RateLimitExceededException ex)
        {
            Response.Headers["Retry-After"] = ex.RetryAfterSeconds.ToString();
            ApplyBrowserIdentity();
            return StatusCode(
                StatusCodes.Status429TooManyRequests,
                ApiResponseFactory.Error<string>(ex.PublicMessage));
        }
        catch (AuthenticationException ex)
        {
            await _errorLog.LogAsync("Auth", "ERROR", ex);
            ApplyBrowserIdentity();
            return Unauthorized(ApiResponseFactory.Error<string>(ex.PublicMessage));
        }
    }

    private void ScheduleEmailOutboxProcessing()
    {
        if (_memoryCache.TryGetValue(EmailOutboxEnqueueCacheKey, out _))
        {
            return;
        }

        _memoryCache.Set(EmailOutboxEnqueueCacheKey, true, TimeSpan.FromSeconds(2));
        _backgroundJobs.Enqueue<EmailOutboxProcessor>(job => job.ProcessPendingAsync());
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequestDto request)
    {
        try
        {
            var response = await _authService.RefreshTokenAsync(request.RefreshToken);
            ApplyBrowserIdentity();
            return Ok(response);
        }
        catch (AuthenticationException ex)
        {
            await _errorLog.LogAsync("Auth", "ERROR", ex);
            ApplyBrowserIdentity();
            return Unauthorized(ApiResponseFactory.Error<string>(ex.PublicMessage));
        }
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [Idempotent]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequestDto request)
    {
        try
        {
            var result = await _passwordResetService.RequestAsync(
                request.UserIdOrEmail,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                ResolveWebBaseUrl());
            if (result.OutboxId.HasValue
                && !_memoryCache.TryGetValue(EmailOutboxEnqueueCacheKey, out _))
            {
                _memoryCache.Set(EmailOutboxEnqueueCacheKey, true, TimeSpan.FromSeconds(2));
                _backgroundJobs.Enqueue<EmailOutboxProcessor>(job => job.ProcessPendingAsync());
            }
        }
        catch (Exception ex)
        {
            await _errorLog.LogAsync("Auth", "ERROR", ex);
        }

        return Ok(ApiResponseFactory.Success(ForgotPasswordResponseMessage));
    }

    [HttpGet("reset-password/validate")]
    [AllowAnonymous]
    public async Task<IActionResult> ValidateResetPasswordToken([FromQuery] string token)
        => Ok(ApiResponseFactory.Success(
            await _passwordResetService.ValidateTokenAsync(token),
            "Reset token validated successfully."));

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [Idempotent]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequestDto request)
    {
        var result = await _passwordResetService.ResetAsync(request.Token, request.NewPassword, request.ConfirmNewPassword);
        var response = ApiResponseFactory.FromResult(result);
        return result.Success ? Ok(response) : BadRequest(response);
    }

    [HttpGet("activate/validate")]
    [AllowAnonymous]
    public async Task<IActionResult> ValidateActivationToken([FromQuery] string token)
        => Ok(ApiResponseFactory.Success(
            await _accountActivationService.ValidateTokenAsync(token, HttpContext.RequestAborted),
            "Activation token validated successfully."));

    [HttpPost("activate")]
    [AllowAnonymous]
    [Idempotent]
    public async Task<IActionResult> ActivateAccount([FromBody] ActivateAccountRequestDto request)
    {
        var result = await _accountActivationService.ActivateAsync(
            request.Token,
            request.NewPassword,
            request.ConfirmNewPassword,
            HttpContext.RequestAborted);
        var response = ApiResponseFactory.FromResult(result);
        return result.Success ? Ok(response) : BadRequest(response);
    }

    private void SetETag(string? rowVersion)
    {
        var etag = RowVersionToken.FormatETag(rowVersion);
        if (etag != null)
        {
            Response.Headers.ETag = etag;
        }
    }

    private string? ResolveWebBaseUrl()
    {
        var origin = Request.Headers.Origin.ToString();
        if (IsAllowedWebOrigin(origin))
        {
            return origin.TrimEnd('/');
        }

        var referer = Request.Headers.Referer.ToString();
        if (Uri.TryCreate(referer, UriKind.Absolute, out var refererUri))
        {
            var refererOrigin = $"{refererUri.Scheme}://{refererUri.Authority}";
            if (IsAllowedWebOrigin(refererOrigin))
            {
                return refererOrigin;
            }
        }

        return null;
    }

    private bool IsAllowedWebOrigin(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        if (_environment.IsDevelopment()
            && (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("::1", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var allowedOrigins = _configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
        return allowedOrigins.Any(allowed =>
            Uri.TryCreate(allowed, UriKind.Absolute, out var allowedUri)
            && string.Equals(allowedUri.GetLeftPart(UriPartial.Authority), uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase));
    }

    private void ApplyBrowserIdentity()
    {
        var issued = _browserIdentity.IssuedBrowserToken;
        if (string.IsNullOrWhiteSpace(issued))
        {
            return;
        }

        if (_browserIdentity.ShouldSetCookie)
        {
            var secure = Request.IsHttps;
            Response.Cookies.Append(_browserIdentity.CookieName, issued, new CookieOptions
            {
                HttpOnly = true,
                Secure = secure,
                SameSite = secure ? SameSiteMode.None : SameSiteMode.Lax,
                Path = "/",
                IsEssential = true,
                Expires = DateTimeOffset.UtcNow.AddYears(2),
            });
        }

        if (_browserIdentity.ShouldSetHeader)
        {
            Response.Headers[BrowserIdentityContext.IssuedHeaderName] = issued;
        }
    }

    [HttpPost("first-login/change-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ChangeFirstLoginPassword([FromBody] FirstLoginPasswordDto request)
    {
        try
        {
            await _authService.ChangeFirstLoginPasswordAsync(request);
            return Ok(ApiResponseFactory.Success("Password changed successfully. Please sign in with your new password."));
        }
        catch (AuthenticationException ex)
        {
            await _errorLog.LogAsync("Auth", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<string>(ex.PublicMessage));
        }
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout([FromBody] LogoutRequestDto? request)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        await _authService.LogoutAsync(userId, request?.RefreshToken ?? string.Empty);
        return Ok(ApiResponseFactory.Success("Logged out successfully"));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> GetCurrentUser()
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        var user = await _authService.GetUserByIdAsync(userId);
        if (user == null)
        {
            return NotFound(ApiResponseFactory.NotFound<UserResponseDto>("User not found."));
        }

        SetETag(user.RowVersion);
        return Ok(ApiResponseFactory.Success(user, "User profile retrieved successfully"));
    }

    [HttpPut("profile")]
    [Authorize]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileDto request)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        var ifMatch = RowVersionToken.FromIfMatch(Request.Headers.IfMatch.ToString());
        if (ifMatch != null)
        {
            request.RowVersion = ifMatch;
        }

        try
        {
            var user = await _authService.UpdateProfileAsync(userId, request);
            if (user == null)
            {
                return NotFound(ApiResponseFactory.NotFound<UserResponseDto>("User not found."));
            }

            SetETag(user.RowVersion);
            return Ok(ApiResponseFactory.Success(user, "Profile updated successfully"));
        }
        catch (AuthenticationException ex)
        {
            await _errorLog.LogAsync("Auth", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<UserResponseDto>(ex.PublicMessage));
        }
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordDto request)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        try
        {
            await _authService.ChangePasswordAsync(userId, request);
            return Ok(ApiResponseFactory.Success("Password changed successfully"));
        }
        catch (AuthenticationException ex)
        {
            await _errorLog.LogAsync("Auth", "ERROR", ex);
            return BadRequest(ApiResponseFactory.Error<string>(ex.PublicMessage));
        }
    }

    [HttpGet("session-time")]
    [Authorize]
    public async Task<IActionResult> GetSessionTimeRemaining()
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized();
        }

        var sessionTime = await _authService.GetSessionTimeRemainingAsync(userId);
        return Ok(sessionTime);
    }
}


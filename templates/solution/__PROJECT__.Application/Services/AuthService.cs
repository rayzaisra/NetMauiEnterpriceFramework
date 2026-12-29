using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.Auth;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Exceptions;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Application.Services;

public class AuthService : IAuthService
{
    private const string InvalidLoginMessage = "We couldn't sign you in. Please check your username and password, then try again.";
    private static readonly TimeSpan RefreshRotationGracePeriod = TimeSpan.FromSeconds(5);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IJWTService _jwtService;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly ICurrentUserService _currentUser;
    private readonly IConfiguration _configuration;
    private readonly IUserSessionNotifier _sessionNotifier;
    private readonly ISecurityPolicyProvider _securityPolicyProvider;
    private readonly IPasswordHistoryService _passwordHistoryService;

    public AuthService(
        IUnitOfWork unitOfWork,
        IJWTService jwtService,
        IPasswordHasherService passwordHasher,
        ICurrentUserService currentUser,
        IConfiguration configuration,
        IUserSessionNotifier sessionNotifier,
        ISecurityPolicyProvider securityPolicyProvider,
        IPasswordHistoryService passwordHistoryService)
    {
        _unitOfWork = unitOfWork;
        _jwtService = jwtService;
        _passwordHasher = passwordHasher;
        _currentUser = currentUser;
        _configuration = configuration;
        _sessionNotifier = sessionNotifier;
        _securityPolicyProvider = securityPolicyProvider;
        _passwordHistoryService = passwordHistoryService;
    }

    public async Task<LoginResponseDto> LoginAsync(LoginRequestDto request)
    {
        var initialUser = await _unitOfWork.UmUserApp.GetByIdAsync(request.UserId);
        if (initialUser == null || initialUser.isActive != true || initialUser.isDeleted == true)
        {
            // Samakan biaya komputasi dengan verifikasi password user yang ada.
            _passwordHasher.HashPassword(request.Password ?? string.Empty);
            throw new AuthenticationException(InvalidLoginMessage);
        }

        var userId = initialUser.user_id;
        var securityPolicy = await _securityPolicyProvider.GetAsync();
        var invalidLogin = false;
        string? revokedSessionId = null;
        LoginResponseDto? response = null;

        await using var transaction = await _unitOfWork.BeginTransactionAsync();
        try
        {
            // Serialize login per user lintas request/instance.
            await _unitOfWork.UmUserAppFlag.AcquireLoginLockAsync(userId);

            var user = await _unitOfWork.UmUserApp.GetByIdAsync(userId);
            if (user == null || user.isActive != true || user.isDeleted == true)
            {
                throw new AuthenticationException(InvalidLoginMessage);
            }

            var flag = await _unitOfWork.UmUserAppFlag.GetByUserIdAsync(userId);
            if (flag == null)
            {
                flag = new um_user_app_flag
                {
                    user_id = user.user_id,
                    is_first_login = true,
                    is_locked = false,
                    is_login = false,
                    failed_password_attempt_count = 0,
                    ip_address = _currentUser.IpAddress,
                    last_login_date = DateTime.Now,
                };
                await _unitOfWork.UmUserAppFlag.AddAsync(flag);
                await _unitOfWork.SaveChangesAsync();
            }

            var userGroup = await _unitOfWork.UmUserGroup.GetByIdAsync(user.user_id);
            var role = userGroup?.group_id;
            var isAdmin = string.Equals(
                role,
                Const.DEFAULT_GROUP_ID_ADMINISTRATOR_CODE,
                StringComparison.Ordinal);
            var now = DateTime.Now;

            if (isAdmin && flag.is_locked == true)
            {
                flag.is_locked = false;
                flag.lockout_until = null;
                flag.lockout_level = 0;
            }
            else if (flag.is_locked == true)
            {
                var lockoutUntil = ResolveLockoutUntil(flag, securityPolicy.LockoutMinutes);
                if (lockoutUntil <= now)
                {
                    // Auto-unlock setelah durasi habis; level dipertahankan untuk backoff berikutnya.
                    flag.is_locked = false;
                    flag.lockout_until = null;
                    flag.failed_password_attempt_count = 0;
                    flag.failed_password_attempt_date = null;
                }
            }

            var hasStoredPassword = !string.IsNullOrEmpty(user.password);
            var isValid = hasStoredPassword
                && _passwordHasher.ValidatePassword(request.Password, user.password!);
            if (!hasStoredPassword)
            {
                _passwordHasher.HashPassword(request.Password ?? string.Empty);
            }

            if (!isValid)
            {
                if (flag.is_locked != true)
                {
                    if (flag.failed_password_attempt_date?.Date != now.Date)
                    {
                        flag.failed_password_attempt_count = 0;
                    }

                    flag.failed_password_attempt_count = (flag.failed_password_attempt_count ?? 0) + 1;
                    flag.failed_password_attempt_date = now;

                    if (!isAdmin && flag.failed_password_attempt_count >= 5)
                    {
                        var nextLevel = (flag.lockout_level ?? 0) + 1;
                        flag.lockout_level = nextLevel;
                        flag.is_locked = true;
                        flag.last_locked_out_date = now;
                        flag.lockout_until = now.Add(
                            GetLockoutDuration(nextLevel, securityPolicy.LockoutMinutes));
                    }

                    await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
                    await _unitOfWork.SaveChangesAsync();
                }

                await transaction.CommitAsync();
                invalidLogin = true;
            }
            else if (string.IsNullOrWhiteSpace(role) || flag.is_locked == true)
            {
                if (flag.is_locked == true && isAdmin)
                {
                    flag.is_locked = false;
                    flag.lockout_until = null;
                    flag.lockout_level = 0;
                    await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
                }

                await _unitOfWork.SaveChangesAsync();
                await transaction.CommitAsync();
                invalidLogin = true;
            }
            else if (flag.is_first_login == true)
            {
                flag.failed_password_attempt_count = 0;
                flag.failed_password_attempt_date = null;
                flag.is_locked = false;
                flag.lockout_until = null;
                flag.lockout_level = 0;
                await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
                await _unitOfWork.SaveChangesAsync();

                response = new LoginResponseDto
                {
                    User = await MapToUserDto(user),
                    UrlDestination = "firstlogin",
                    RequiresPasswordChange = true,
                    PasswordWarning = "Please change the default password before signing in.",
                };
                await transaction.CommitAsync();
            }
            else
            {
                var sessionId = Guid.NewGuid().ToString("N");
                var previousSessionId = flag.session_id;
                flag.failed_password_attempt_count = 0;
                flag.failed_password_attempt_date = null;
                flag.last_login_date = now;
                flag.is_login = true;
                flag.ip_address = _currentUser.IpAddress;
                flag.session_id = sessionId;
                flag.is_locked = false;
                flag.lockout_until = null;
                flag.lockout_level = 0;

                await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
                await _unitOfWork.UmUserAppSession.UpsertAsync(user.user_id, sessionId);
                await _unitOfWork.RefreshTokens.RevokeAllUserTokensAsync(user.user_id);

                var passwordExpired = IsPasswordExpired(user, securityPolicy);
                var accessToken = _jwtService.GenerateAccessToken(user, new[] { role! }, sessionId, passwordExpired);
                var rawRefreshToken = _jwtService.GenerateRefreshToken();
                var refreshExpiry = request.RememberMe
                    ? DateTime.UtcNow.AddDays(GetConfigInt("Jwt:RememberMeExpirationDays", 30))
                    : DateTime.UtcNow.AddHours(GetConfigInt("Jwt:SessionRefreshTokenHours", 12));

                var refreshEntity = new um_user_refresh_token
                {
                    user_id = user.user_id,
                    refresh_token = HashRefreshToken(rawRefreshToken),
                    expiry_date = refreshExpiry,
                    is_revoked = false,
                    remember_me = request.RememberMe,
                    createdDate = now,
                    isActive = true,
                    isDeleted = false,
                };

                await _unitOfWork.RefreshTokens.AddAsync(refreshEntity);
                await _unitOfWork.SaveChangesAsync();
                await _unitOfWork.PasswordResetTokens.InvalidateAllForUserAsync(
                    user.user_id,
                    null,
                    DateTime.UtcNow);

                response = new LoginResponseDto
                {
                    AccessToken = accessToken,
                    RefreshToken = rawRefreshToken,
                    AccessTokenExpiry = DateTime.UtcNow.AddMinutes(
                        GetConfigInt("Jwt:AccessTokenExpirationMinutes", 15)),
                    RefreshTokenExpiry = refreshEntity.expiry_date,
                    User = await MapToUserDto(user),
                    UrlDestination = "login",
                    IsPasswordExpiry = false,
                    PasswordWarning = string.Empty,
                };

                ApplyPasswordExpiryPolicy(user, flag, securityPolicy, response);
                await transaction.CommitAsync();

                if (!string.Equals(previousSessionId, sessionId, StringComparison.Ordinal))
                {
                    revokedSessionId = previousSessionId;
                }
            }
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        if (invalidLogin)
        {
            throw new AuthenticationException(InvalidLoginMessage);
        }

        if (!string.IsNullOrWhiteSpace(revokedSessionId))
        {
            await _sessionNotifier.NotifySessionRevokedAsync(userId, revokedSessionId);
        }

        return response!;
    }

    public async Task<LoginResponseDto> RefreshTokenAsync(string refreshToken)
    {
        var tokenHash = HashRefreshToken(refreshToken);
        var storedToken = await _unitOfWork.RefreshTokens.GetByTokenHashAsync(tokenHash);

        if (storedToken == null || storedToken.expiry_date < DateTime.UtcNow)
        {
            throw new AuthenticationException("Invalid or expired refresh token.");
        }

        if (storedToken.is_revoked)
        {
            if (!IsWithinRotationGracePeriod(storedToken, DateTime.Now))
            {
                await HandleRefreshTokenReuseAsync(storedToken);
            }

            throw new AuthenticationException("Invalid or expired refresh token.");
        }

        string? failedMessage = null;
        string? idleSessionId = null;
        string? idleUserId = null;
        LoginResponseDto? response = null;

        await using var transaction = await _unitOfWork.BeginTransactionAsync();
        try
        {
            var now = DateTime.Now;
            var revoked = await _unitOfWork.RefreshTokens.TryRevokeAsync(
                storedToken.id,
                now,
                _currentUser.UserId ?? "system",
                "REFRESH_ROTATION");
            if (!revoked)
            {
                throw new AuthenticationException("Invalid or expired refresh token.");
            }

            var user = await _unitOfWork.UmUserApp.GetByIdAsync(storedToken.user_id ?? string.Empty);
            if (user == null || user.isActive != true || user.isDeleted == true)
            {
                throw new AuthenticationException("Account is deactivated.");
            }

            var flag = await _unitOfWork.UmUserAppFlag.GetByUserIdAsync(user.user_id);
            var sessionId = flag?.session_id;
            if (flag == null
                || flag.is_login != true
                || string.IsNullOrWhiteSpace(sessionId))
            {
                await _unitOfWork.SaveChangesAsync();
                await transaction.CommitAsync();
                failedMessage = "Session is no longer active.";
            }
            else
            {
                var session = await _unitOfWork.UmUserAppSession.GetByUserIdAsync(user.user_id);
                var idleTimeout = GetIdleTimeout();
                var lastActivityUtc = NormalizeUtc(session?.last_activity);
                if (!lastActivityUtc.HasValue || DateTime.UtcNow - lastActivityUtc.Value > idleTimeout)
                {
                    await _unitOfWork.RefreshTokens.RevokeAllUserTokensAsync(user.user_id);
                    flag.is_login = false;
                    flag.session_id = null;
                    await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
                    await _unitOfWork.UmUserAppSession.RemoveAsync(user.user_id);
                    await _unitOfWork.SaveChangesAsync();
                    await transaction.CommitAsync();
                    idleUserId = user.user_id;
                    idleSessionId = sessionId;
                    failedMessage = "Session expired due to inactivity.";
                }
                else
                {
                    var userGroup = await _unitOfWork.UmUserGroup.GetByIdAsync(user.user_id);
                    var roles = string.IsNullOrWhiteSpace(userGroup?.group_id)
                        ? Array.Empty<string>()
                        : new[] { userGroup!.group_id! };

                    await _unitOfWork.UmUserAppSession.UpsertAsync(user.user_id, sessionId);
                    var accessToken = _jwtService.GenerateAccessToken(user, roles, sessionId);
                    var newRawRefreshToken = _jwtService.GenerateRefreshToken();

                    var refreshExpiry = storedToken.remember_me == true
                        ? DateTime.UtcNow.AddDays(GetConfigInt("Jwt:RememberMeExpirationDays", 30))
                        : DateTime.UtcNow.AddHours(GetConfigInt("Jwt:SessionRefreshTokenHours", 12));
                    var newRefreshEntity = new um_user_refresh_token
                    {
                        user_id = user.user_id,
                        refresh_token = HashRefreshToken(newRawRefreshToken),
                        expiry_date = refreshExpiry,
                        is_revoked = false,
                        remember_me = storedToken.remember_me,
                        createdDate = now,
                        isActive = true,
                        isDeleted = false,
                    };

                    await _unitOfWork.RefreshTokens.AddAsync(newRefreshEntity);
                    await _unitOfWork.SaveChangesAsync();

                    response = new LoginResponseDto
                    {
                        AccessToken = accessToken,
                        RefreshToken = newRawRefreshToken,
                        AccessTokenExpiry = DateTime.UtcNow.AddMinutes(
                            GetConfigInt("Jwt:AccessTokenExpirationMinutes", 15)),
                        RefreshTokenExpiry = newRefreshEntity.expiry_date,
                        User = await MapToUserDto(user),
                    };
                    await transaction.CommitAsync();
                }
            }
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        if (!string.IsNullOrWhiteSpace(idleUserId) && !string.IsNullOrWhiteSpace(idleSessionId))
        {
            await _sessionNotifier.NotifySessionIdleExpiredAsync(idleUserId, idleSessionId);
        }

        if (failedMessage != null)
        {
            throw new AuthenticationException(failedMessage);
        }

        return response!;
    }

    public async Task LogoutAsync(string userId, string refreshToken)
    {
        await _unitOfWork.RefreshTokens.RevokeAllUserTokensAsync(userId);
        var flag = await _unitOfWork.UmUserAppFlag.GetByUserIdAsync(userId);
        if (flag != null)
        {
            flag.is_login = false;
            flag.session_id = null;
            await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
        }

        await _unitOfWork.UmUserAppSession.RemoveAsync(userId);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<UserResponseDto?> GetUserByIdAsync(string userId)
    {
        var user = await _unitOfWork.UmUserApp.GetByIdAsync(userId);
        return user == null ? null : await MapToUserDto(user);
    }

    public async Task<SessionTimeResponseDto> GetSessionTimeRemainingAsync(string userId)
    {
        var session = await _unitOfWork.UmUserAppSession.GetByUserIdAsync(userId);
        var idleTimeoutMinutes = GetConfigInt("Jwt:IdleTimeoutMinutes", 15);
        var idleTimeout = TimeSpan.FromMinutes(idleTimeoutMinutes);
        var lastActivityUtc = NormalizeUtc(session?.last_activity);

        var idleRemainingSeconds = 0;
        if (lastActivityUtc.HasValue)
        {
            var remaining = idleTimeout - (DateTime.UtcNow - lastActivityUtc.Value);
            idleRemainingSeconds = Math.Max(0, (int)Math.Floor(remaining.TotalSeconds));
        }

        return new SessionTimeResponseDto
        {
            RemainingSeconds = idleRemainingSeconds,
            IdleRemainingSeconds = idleRemainingSeconds,
            IdleTimeoutMinutes = idleTimeoutMinutes,
        };
    }

    public async Task<UserResponseDto?> UpdateProfileAsync(string userId, UpdateProfileDto request)
    {
        var user = await _unitOfWork.UmUserApp.GetByIdAsync(userId);
        if (user == null)
        {
            throw new AuthenticationException("User not found.");
        }

        if (!RowVersionToken.Matches(user.row_version, request.RowVersion))
        {
            throw new ConcurrencyConflictException();
        }

        user.full_name = request.FullName;
        user.email = request.Email;
        user.phone_number = request.PhoneNumber;
        user.gender_id = request.GenderId;
        user.modifiedDate = DateTime.Now;
        await _unitOfWork.UmUserApp.UpdateAsync(user);
        await _unitOfWork.SaveChangesAsync();

        return await MapToUserDto(user);
    }

    public async Task ChangeFirstLoginPasswordAsync(FirstLoginPasswordDto request)
    {
        var user = await _unitOfWork.UmUserApp.GetByIdAsync(request.UserId);
        if (user == null || user.isActive != true || user.isDeleted == true)
        {
            _passwordHasher.HashPassword(request.CurrentPassword ?? string.Empty);
            throw new AuthenticationException(InvalidLoginMessage);
        }

        if (!_passwordHasher.ValidatePassword(request.CurrentPassword, user.password ?? string.Empty))
        {
            throw new AuthenticationException(InvalidLoginMessage);
        }

        if (!string.Equals(request.NewPassword, request.ConfirmNewPassword, StringComparison.Ordinal))
        {
            throw new AuthenticationException("New password and confirmation do not match.");
        }

        var policyError = PasswordPolicy.Validate(request.NewPassword, user.user_id);
        if (policyError != null)
        {
            throw new AuthenticationException(policyError);
        }

        if (await _passwordHistoryService.IsPasswordReusedAsync(user.user_id, user.password, request.NewPassword))
        {
            throw new AuthenticationException("Password has been used before. Please use a new password.");
        }

        var flag = await _unitOfWork.UmUserAppFlag.GetByUserIdAsync(user.user_id);
        if (flag?.is_first_login != true)
        {
            throw new AuthenticationException("First login password change is not required.");
        }

        var now = DateTime.Now;
        await _passwordHistoryService.RecordPasswordAsync(user.user_id, user.password, user.user_id);
        user.password = _passwordHasher.HashPassword(request.NewPassword);
        user.last_password_change_date = now;
        user.modifiedDate = now;
        await _unitOfWork.UmUserApp.UpdateAsync(user);

        flag.is_first_login = false;
        flag.is_login = false;
        flag.session_id = null;
        flag.last_password_changed_date = now;
        flag.failed_password_attempt_count = 0;
        flag.failed_password_attempt_date = null;
        await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
        await RevokeSessionsAsync(user.user_id);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task ChangePasswordAsync(string userId, ChangePasswordDto request)
    {
        var user = await _unitOfWork.UmUserApp.GetByIdAsync(userId);
        if (user == null)
        {
            throw new AuthenticationException("User not found.");
        }

        if (!_passwordHasher.ValidatePassword(request.CurrentPassword, user.password ?? string.Empty))
        {
            throw new AuthenticationException("Current password is incorrect.");
        }

        if (request.NewPassword != request.ConfirmNewPassword)
        {
            throw new AuthenticationException("New password and confirmation do not match.");
        }

        var policyError = PasswordPolicy.Validate(request.NewPassword, user.user_id);
        if (policyError != null)
        {
            throw new AuthenticationException(policyError);
        }

        if (await _passwordHistoryService.IsPasswordReusedAsync(user.user_id, user.password, request.NewPassword))
        {
            throw new AuthenticationException("Password has been used before. Please use a new password.");
        }

        var now = DateTime.Now;
        await _passwordHistoryService.RecordPasswordAsync(user.user_id, user.password, user.user_id);
        user.password = _passwordHasher.HashPassword(request.NewPassword);
        user.last_password_change_date = now;
        user.modifiedDate = now;
        await _unitOfWork.UmUserApp.UpdateAsync(user);

        var flag = await _unitOfWork.UmUserAppFlag.GetByUserIdAsync(userId);
        if (flag != null)
        {
            flag.is_first_login = false;
            flag.is_login = false;
            flag.session_id = null;
            flag.last_password_changed_date = now;
            await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
        }

        await RevokeSessionsAsync(userId);
        await _unitOfWork.SaveChangesAsync();
    }

    private async Task<UserResponseDto> MapToUserDto(um_user_app user)
    {
        var userGroup = await _unitOfWork.UmUserGroup.GetByIdAsync(user.user_id);
        var flag = await _unitOfWork.UmUserAppFlag.GetByUserIdAsync(user.user_id);
        var roleName = userGroup?.group_id == null
            ? null
            : await _unitOfWork.UmUserGroup.GetGroupNameAsync(userGroup.group_id);

        var isSuperAdmin = string.Equals(userGroup?.group_id, "00", StringComparison.Ordinal);

        return new UserResponseDto
        {
            RowVersion = RowVersionToken.ToToken(user.row_version),
            UserId = user.user_id,
            UserName = user.user_id,
            FullName = user.full_name,
            RoleId = userGroup?.group_id,
            RoleName = roleName,
            Email = user.email,
            PhoneNumber = user.phone_number,
            GenderId = user.gender_id,
            LastLoginDate = flag?.last_login_date ?? DateTime.Now,
            LastPasswordChangeDate = user.last_password_change_date,
            LastIpAddress = flag?.ip_address,
            CanAddEdit = isSuperAdmin || userGroup?.can_add_edit == true,
            CanDelete = isSuperAdmin || userGroup?.can_delete == true,
            CanReadOnly = !isSuperAdmin && userGroup?.can_read_only == true,
            IsActive = user.isActive == true,
        };
    }

    private static bool IsPasswordExpired(um_user_app user, SecurityPolicySettings policy)
    {
        if (policy.PasswordExpiryDays <= 0)
        {
            return false;
        }

        var lastChange = user.last_password_change_date ?? DateTime.Now.AddDays(-7);
        return DateTime.Now >= lastChange.AddDays(policy.PasswordExpiryDays);
    }

    private static void ApplyPasswordExpiryPolicy(
        um_user_app user,
        um_user_app_flag flag,
        SecurityPolicySettings policy,
        LoginResponseDto response)
    {
        if (policy.PasswordExpiryDays > 0)
        {
            var lastChange = user.last_password_change_date ?? DateTime.Now.AddDays(-7);
            var expiryDate = lastChange.AddDays(policy.PasswordExpiryDays);
            var warningDate = expiryDate.AddDays(-policy.PasswordWarningDays);

            if (DateTime.Now >= expiryDate)
            {
                response.IsPasswordExpiry = true;
                response.PasswordWarning = "Your password has expired. Please change your password.";
                response.UrlDestination = "changepassword";
            }
            else if (policy.PasswordWarningDays > 0 && DateTime.Now >= warningDate)
            {
                var remainingDays = Math.Max(0, (int)Math.Ceiling((expiryDate - DateTime.Now).TotalDays));
                response.PasswordWarning = $"Your password will expire in {remainingDays} day(s). Please change it soon.";
            }
        }

        if (flag.is_first_login == true)
        {
            response.UrlDestination = "changepassword";
            response.PasswordWarning = "Please change your password on first login.";
        }
    }

    private async Task RevokeSessionsAsync(string userId)
    {
        await _unitOfWork.RefreshTokens.RevokeAllUserTokensAsync(userId);
        await _unitOfWork.UmUserAppSession.RemoveAsync(userId);
        await _unitOfWork.PasswordResetTokens.InvalidateAllForUserAsync(userId, null, DateTime.UtcNow);
    }

    private async Task HandleRefreshTokenReuseAsync(um_user_refresh_token storedToken)
    {
        var userId = storedToken.user_id;
        if (string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        string? revokedSessionId = null;
        await using var transaction = await _unitOfWork.BeginTransactionAsync();
        try
        {
            await _unitOfWork.RefreshTokens.RevokeAllActiveForReuseAsync(
                userId,
                DateTime.Now,
                _currentUser.UserId ?? "system",
                "REFRESH_TOKEN_REUSE");

            var flag = await _unitOfWork.UmUserAppFlag.GetByUserIdAsync(userId);
            if (flag != null)
            {
                revokedSessionId = flag.session_id;
                flag.is_login = false;
                flag.session_id = null;
                await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
            }

            await _unitOfWork.UmUserAppSession.RemoveAsync(userId);
            await _unitOfWork.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        if (!string.IsNullOrWhiteSpace(revokedSessionId))
        {
            await _sessionNotifier.NotifySessionRevokedAsync(userId, revokedSessionId);
        }
    }

    private static bool IsWithinRotationGracePeriod(
        um_user_refresh_token storedToken,
        DateTime now)
    {
        if (!string.Equals(storedToken.revoked_reason, "REFRESH_ROTATION", StringComparison.Ordinal)
            || !storedToken.modifiedDate.HasValue)
        {
            return false;
        }

        var age = now - storedToken.modifiedDate.Value;
        return age >= TimeSpan.Zero && age <= RefreshRotationGracePeriod;
    }

    private static DateTime ResolveLockoutUntil(um_user_app_flag flag, int lockoutMinutes)
    {
        if (flag.lockout_until.HasValue)
        {
            return flag.lockout_until.Value;
        }

        if (flag.last_locked_out_date.HasValue)
        {
            return flag.last_locked_out_date.Value.AddMinutes(Math.Max(1, lockoutMinutes));
        }

        // Data legacy yang terkunci tanpa timestamp tidak boleh terkunci permanen.
        return DateTime.MinValue;
    }

    private static TimeSpan GetLockoutDuration(int level, int lockoutMinutes)
    {
        var baseMinutes = Math.Max(1, lockoutMinutes);
        var exponent = Math.Clamp(level - 1, 0, 10);
        var minutes = baseMinutes * Math.Pow(2, exponent);
        return TimeSpan.FromMinutes(Math.Min(minutes, TimeSpan.FromHours(24).TotalMinutes));
    }

    private TimeSpan GetIdleTimeout()
        => TimeSpan.FromMinutes(GetConfigInt("Jwt:IdleTimeoutMinutes", 15));

    private static DateTime? NormalizeUtc(DateTime? value)
    {
        if (!value.HasValue)
        {
            return null;
        }

        return value.Value.Kind switch
        {
            DateTimeKind.Utc => value.Value,
            DateTimeKind.Local => value.Value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value.Value, DateTimeKind.Utc),
        };
    }

    private int GetConfigInt(string key, int defaultValue)
    {
        return int.TryParse(_configuration[key], out var value) ? value : defaultValue;
    }

    private static string HashRefreshToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToBase64String(bytes);
    }
}

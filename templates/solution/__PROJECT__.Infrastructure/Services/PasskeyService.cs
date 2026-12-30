using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Fido2NetLib;
using Fido2NetLib.Objects;

using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.DTOs.Auth;
using __PROJECT__.Application.Exceptions;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Infrastructure.Services;

public class PasskeyService : IPasskeyService
{
    private const string RegisterPurpose = "register";
    private const string StepUpPurpose = "stepup";
    private static readonly TimeSpan ChallengeTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StepUpGrantTtl = TimeSpan.FromMinutes(2);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IFido2 _fido2;
    private readonly IConfiguration _configuration;
    private readonly IErrorLogService _errorLog;

    public PasskeyService(
        IUnitOfWork unitOfWork,
        IFido2 fido2,
        IConfiguration configuration,
        IErrorLogService errorLog)
    {
        _unitOfWork = unitOfWork;
        _fido2 = fido2;
        _configuration = configuration;
        _errorLog = errorLog;
    }

    public async Task<PasskeyRegisterOptionsResponseDto> GetRegisterOptionsAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await GetAdminUserAsync(userId, cancellationToken);
        var existing = await _unitOfWork.WebauthnCredentials.GetByUserIdAsync(userId, cancellationToken);
        var existingDescriptors = existing
            .Select(e => new PublicKeyCredentialDescriptor(e.credential_id))
            .ToList();

        var fidoUser = new Fido2User
        {
            Id = Encoding.UTF8.GetBytes(user.user_id),
            Name = user.user_id,
            DisplayName = user.full_name ?? user.user_id,
        };

        var options = _fido2.RequestNewCredential(new RequestNewCredentialParams
        {
            User = fidoUser,
            ExcludeCredentials = existingDescriptors,
            AuthenticatorSelection = AuthenticatorSelection.Default,
            AttestationPreference = AttestationConveyancePreference.None,
        });

        var now = DateTime.Now;
        await _unitOfWork.WebauthnChallenges.InvalidateActiveForUserPurposeAsync(userId, RegisterPurpose, now, cancellationToken);
        var challenge = new um_user_webauthn_challenge
        {
            id = Guid.NewGuid(),
            user_id = userId,
            purpose = RegisterPurpose,
            challenge = Convert.ToBase64String(options.Challenge),
            options_json = options.ToJson(),
            expires_at = DateTime.UtcNow.Add(ChallengeTtl),
            created_date = now,
        };
        await _unitOfWork.WebauthnChallenges.AddAsync(challenge, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new PasskeyRegisterOptionsResponseDto
        {
            ChallengeId = challenge.id.ToString(),
            OptionsJson = challenge.options_json,
        };
    }

    public async Task<PasskeyCredentialDto> CompleteRegisterAsync(string userId, string? ipAddress, PasskeyRegisterCompleteRequestDto request, CancellationToken cancellationToken = default)
    {
        _ = await GetAdminUserAsync(userId, cancellationToken);
        if (!Guid.TryParse(request.ChallengeId, out var challengeId))
        {
            throw new InvalidOperationException("Invalid passkey challenge.");
        }

        var challenge = await _unitOfWork.WebauthnChallenges.GetByIdAsync(challengeId, cancellationToken);
        if (challenge == null || challenge.user_id != userId || challenge.purpose != RegisterPurpose || challenge.used_at != null || challenge.expires_at <= DateTime.UtcNow)
        {
            throw new InvalidOperationException("Passkey challenge is invalid or expired.");
        }

        var options = CredentialCreateOptions.FromJson(challenge.options_json);
        var attestation = JsonSerializer.Deserialize<AuthenticatorAttestationRawResponse>(request.AttestationJson)
            ?? throw new InvalidOperationException("Invalid passkey attestation.");

        var credential = await _fido2.MakeNewCredentialAsync(new MakeNewCredentialParams
        {
            AttestationResponse = attestation,
            OriginalOptions = options,
            IsCredentialIdUniqueToUserCallback = async (args, ct) => !await _unitOfWork.WebauthnCredentials.ExistsByCredentialIdAsync(args.CredentialId, ct),
        }, cancellationToken);

        var now = DateTime.Now;
        await _unitOfWork.WebauthnChallenges.TryConsumeAsync(challenge.id, DateTime.UtcNow, cancellationToken);
        await _unitOfWork.WebauthnCredentials.AddAsync(new um_user_webauthn_credential
        {
            user_id = userId,
            credential_id = credential.Id,
            public_key = credential.PublicKey,
            user_handle = credential.User.Id,
            sign_count = credential.SignCount,
            cred_type = "public-key",
            aa_guid = credential.AaGuid,
            attestation_format = credential.AttestationFormat,
            transports_json = credential.Transports == null ? null : JsonSerializer.Serialize(credential.Transports),
            friendly_name = string.IsNullOrWhiteSpace(request.FriendlyName) ? "Passkey" : request.FriendlyName.Trim(),
            is_active = true,
            created_date = now,
            created_by_ip = ipAddress,
        }, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new PasskeyCredentialDto
        {
            CredentialId = Convert.ToBase64String(credential.Id),
            FriendlyName = string.IsNullOrWhiteSpace(request.FriendlyName) ? "Passkey" : request.FriendlyName.Trim(),
            CreatedDate = now,
            IsActive = true,
        };
    }

    public async Task<List<PasskeyCredentialDto>> ListCredentialsAsync(string actorUserId, string? targetUserId, CancellationToken cancellationToken = default)
    {
        _ = await GetAdminUserAsync(actorUserId, cancellationToken);
        var userId = string.IsNullOrWhiteSpace(targetUserId) ? actorUserId : targetUserId.Trim();
        _ = await GetAdminUserAsync(userId, cancellationToken);
        var items = await _unitOfWork.WebauthnCredentials.GetByUserIdAsync(userId, cancellationToken);
        return items.Select(Map).ToList();
    }

    public async Task RevokeCredentialAsync(string actorUserId, long credentialId, string? reason, string? ipAddress, CancellationToken cancellationToken = default)
    {
        _ = await GetAdminUserAsync(actorUserId, cancellationToken);
        var credential = await _unitOfWork.WebauthnCredentials.GetByIdAsync(credentialId, cancellationToken)
            ?? throw new KeyNotFoundException("Passkey credential not found.");
        _ = await GetAdminUserAsync(credential.user_id, cancellationToken);

        if (credential.is_active != true)
        {
            return;
        }

        credential.is_active = false;
        credential.revoked_date = DateTime.Now;
        credential.revoked_by = actorUserId;
        await _unitOfWork.WebauthnCredentials.UpdateAsync(credential, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        try
        {
            await _errorLog.LogAsync("Passkey", "INFO",
                new InvalidOperationException($"Passkey revoked. actor={actorUserId}; target={credential.user_id}; credentialId={credentialId}; reason={reason ?? "-"}; ip={ipAddress ?? "-"}"));
        }
        catch { }
    }

    public async Task<PasskeyStepUpOptionsResponseDto> GetStepUpOptionsAsync(string userId, PasskeyStepUpOptionsRequestDto request, CancellationToken cancellationToken = default)
    {
        _ = await GetAdminUserAsync(userId, cancellationToken);
        var credentials = await _unitOfWork.WebauthnCredentials.GetActiveByUserIdAsync(userId, cancellationToken);
        if (credentials.Count == 0)
        {
            throw new InvalidOperationException("No active passkey is registered for this admin account.");
        }

        var allowed = credentials.Select(c => new PublicKeyCredentialDescriptor(c.credential_id)).ToList();
        var options = _fido2.GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = allowed,
            UserVerification = UserVerificationRequirement.Preferred,
        });

        var now = DateTime.Now;
        var purpose = NormalizePurpose(request.Purpose);
        await _unitOfWork.WebauthnChallenges.InvalidateActiveForUserPurposeAsync(userId, purpose, now, cancellationToken);
        var challenge = new um_user_webauthn_challenge
        {
            id = Guid.NewGuid(),
            user_id = userId,
            purpose = purpose,
            challenge = Convert.ToBase64String(options.Challenge),
            options_json = options.ToJson(),
            expires_at = DateTime.UtcNow.Add(ChallengeTtl),
            created_date = now,
        };
        await _unitOfWork.WebauthnChallenges.AddAsync(challenge, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new PasskeyStepUpOptionsResponseDto
        {
            ChallengeId = challenge.id.ToString(),
            OptionsJson = challenge.options_json,
        };
    }

    public async Task<PasskeyStepUpCompleteResponseDto> CompleteStepUpAsync(string userId, string? ipAddress, PasskeyStepUpCompleteRequestDto request, CancellationToken cancellationToken = default)
    {
        _ = await GetAdminUserAsync(userId, cancellationToken);
        if (!Guid.TryParse(request.ChallengeId, out var challengeId))
        {
            throw new InvalidOperationException("Invalid passkey challenge.");
        }

        var challenge = await _unitOfWork.WebauthnChallenges.GetByIdAsync(challengeId, cancellationToken);
        if (challenge == null || challenge.user_id != userId || !IsStepUpPurpose(challenge.purpose) || challenge.used_at != null || challenge.expires_at <= DateTime.UtcNow)
        {
            throw new InvalidOperationException("Passkey challenge is invalid or expired.");
        }

        var options = AssertionOptions.FromJson(challenge.options_json);
        var assertion = JsonSerializer.Deserialize<AuthenticatorAssertionRawResponse>(request.AssertionJson)
            ?? throw new InvalidOperationException("Invalid passkey assertion.");
        var assertionCredentialId = CoerceToBytes(assertion.Id);
        var credential = await _unitOfWork.WebauthnCredentials.GetByCredentialIdAsync(assertionCredentialId, cancellationToken)
            ?? throw new InvalidOperationException("Passkey credential was not found.");

        if (credential.user_id != userId || credential.is_active != true)
        {
            throw new InvalidOperationException("Passkey credential is not valid for this user.");
        }

        var result = await _fido2.MakeAssertionAsync(new MakeAssertionParams
        {
            AssertionResponse = assertion,
            OriginalOptions = options,
            StoredPublicKey = credential.public_key ?? Array.Empty<byte>(),
            StoredSignatureCounter = (uint)(credential.sign_count ?? 0),
            IsUserHandleOwnerOfCredentialIdCallback = async (args, ct) =>
            {
                var owner = await _unitOfWork.WebauthnCredentials.GetByCredentialIdAsync(args.CredentialId, ct);
                return owner != null && owner.user_id == userId && owner.is_active == true;
            },
        }, cancellationToken);

        credential.sign_count = (long)result.SignCount;
        credential.last_used_date = DateTime.Now;
        await _unitOfWork.WebauthnCredentials.UpdateAsync(credential, cancellationToken);

        var grant = GenerateGrantToken();
        challenge.step_up_grant_hash = HashGrant(grant);
        challenge.expires_at = DateTime.UtcNow.Add(StepUpGrantTtl);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new PasskeyStepUpCompleteResponseDto
        {
            StepUpToken = grant,
            ExpiresAtUtc = challenge.expires_at,
        };
    }

    public async Task<bool> ValidateStepUpGrantAsync(string userId, string purpose, string grantToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(grantToken))
        {
            return false;
        }

        var hash = HashGrant(grantToken);
        var challenge = await _unitOfWork.WebauthnChallenges.GetActiveByGrantHashAsync(hash, cancellationToken);
        if (challenge == null || challenge.user_id != userId || !string.Equals(challenge.purpose, NormalizePurpose(purpose), StringComparison.Ordinal))
        {
            return false;
        }

        return await _unitOfWork.WebauthnChallenges.TryConsumeGrantAsync(challenge.id, hash, DateTime.UtcNow, cancellationToken);
    }

    private async Task<um_user_app> GetAdminUserAsync(string userId, CancellationToken cancellationToken)
    {
        var user = await _unitOfWork.UmUserApp.GetByIdAsync(userId)
            ?? throw new KeyNotFoundException("User not found.");
        var group = await _unitOfWork.UmUserGroup.GetByIdAsync(userId);
        if (!string.Equals(group?.group_id, Const.DEFAULT_GROUP_ID_ADMINISTRATOR_CODE, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Passkey is only available for admin users.");
        }
        return user;
    }

    private static string NormalizePurpose(string? purpose)
        => string.IsNullOrWhiteSpace(purpose) ? StepUpPurpose : $"stepup:{purpose.Trim().ToLowerInvariant()}";

    private static bool IsStepUpPurpose(string? purpose)
        => !string.IsNullOrWhiteSpace(purpose) && purpose.StartsWith("stepup", StringComparison.OrdinalIgnoreCase);

    private static string GenerateGrantToken()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string HashGrant(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static byte[] CoerceToBytes(object? value)
    {
        if (value is byte[] bytes) return bytes;
        if (value is string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return Array.Empty<byte>();
            try { return Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight((s.Length + 3) & ~3, '=')); }
            catch { return Encoding.UTF8.GetBytes(s); }
        }
        return Array.Empty<byte>();
    }

    private static PasskeyCredentialDto Map(um_user_webauthn_credential entity)
        => new()
        {
            Id = entity.id,
            CredentialId = Convert.ToBase64String(entity.credential_id),
            FriendlyName = entity.friendly_name,
            CreatedDate = entity.created_date,
            LastUsedDate = entity.last_used_date,
            IsActive = entity.is_active == true,
        };
}

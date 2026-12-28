# API, authentication, and configuration

## API conventions

- Controllers use `[ApiController]` and `[Route("api/[controller]")]`.
- Authenticated controllers use `[Authorize]`.
- Do not use `[Authorize(Roles = "00")]` for maintenance/business endpoints that
  a non-`00` group may access. Use
  `[RequireMenuAccess(PermissionAction.Action, "MENU-UNIQUE")]`; group `00`
  bypasses it, while other groups need an active `um_group_menu` row and the
  appropriate `um_user_group` flag.
- Reserve `[Authorize(Roles = "00")]` for endpoints that must stay
  super-admin-only regardless of database configuration.
- `[AllowAnonymous]` is limited to authentication/health/bootstrap endpoints.
- `PermissionService` is fail-closed: non-superadmin calls with empty/blank
  `menuUniques` are denied (no menu-less global actions currently exempt).
  Screen/report access requires an active role and active/approved mapping.
- Dropdown permissions: `dropdown/groups` -> `MNT-ROLE-LST` or `MNT-MENU-MAP`,
  `dropdown/users` -> `MNT-ROLE-LST`, `dropdown/genders` -> `MNT-USER-LST`,
  `dropdown/menu-icons` and `dropdown/menu-parent-levels` -> `MNT-MENU-LST`.
- Dynamic screens check `CanAccessScreenAsync`/`HasScreenAccessAsync`;
  reports check `HasReportAccessAsync(reportId, action)`; superadmin `"00"`
  bypasses mapping. All endpoints must be fail-closed.
- Export queue checks the same menu/report/screen `Export` permission before
  enqueue and records a `tb_export_job` row (Queued/Processing/Completed/Failed,
  owner, file_name, expiry). Queue uses `Export:MaxActiveJobsPerUser`,
  `Export:MaxExportRows`, and `Export:RetentionHours`; `Idempotency-Key` uses
  `tb_idempotency_key` (same key+hash replays stored response, different hash
  returns 409).
- Export status/download require owner or superadmin; missing or not-owned
  returns uniform 404 envelope. GET download must not delete files; expiry is
  handled by the background cleanup service and status comes from the job row.
- Exports sanitize formula injection (Excel/TXT), omit sensitive columns
  (password/secret/token/configuration_json), cap PDF rows at 5000, and notify
  only after completion.
- Do not accidentally expose dropdowns or lookups that contain admin data.
- Preserve the existing response envelope (`ApiResponse<T>` /
  `BaseGeneralResponse` / `PaginatedResponse<T>` /
  `GeneralListResponseDto<T>`).
- Do not return EF entities directly.
- Log unexpected exceptions through `IErrorLogService`; return the established
  error envelope.
- The API owns JWT validation, refresh/session validation, CORS, rate limiting,
  Hangfire, SignalR, and Swagger.
- Authorization uses a default-deny fallback policy; anonymous endpoints must
  be explicitly marked `[AllowAnonymous]` and reviewed.
- JWT validation is locked to HS512 (`ValidAlgorithms`) with
  `RequireExpirationTime = true`; `access_token` query is accepted only under
  `/userHub` for SignalR.
- Development CORS allows localhost/127.0.0.1; production requires valid
  non-empty `Cors:AllowedOrigins` and fails startup otherwise.
- `SecurityHeadersMiddleware` applies security headers/CSP; Kestrel
  `AddServerHeader=false`; HSTS is enabled outside Development.
- Rate limiting uses the appsettings rules; `IpRateLimiting:DistributedStore`
  can store counters in the audit DB `tb_rate_limit_counter` with periodic
  cleanup. 429 responses use the standard API envelope.
- Reverse proxy headers are trusted only when `ReverseProxy:Enabled=true` and
  `KnownProxies`/`KnownNetworks` are configured; never parse `X-Forwarded-For`
  or `X-Real-IP` directly in application code.
- The API default development profile is `https` on port `7143`;
  Web uses `https://localhost:7143`; Android emulator uses
  `https://10.0.2.2:7143`.
- Visual Studio IIS Express can expose the same API on `44333`. The Web client
  probes `ApiFallbackUrls` in Development, which includes both `7143` and
  `44333`; keep that fallback when changing launch profiles and rebuild Web so
  `appsettings.Development.json` is regenerated.
- MAUI also probes `44333`, `7143`, and `44325` during startup. Windows MAUI can
  use IIS Express on `https://localhost:44333`. Android emulator should use the
  Kestrel profile on `0.0.0.0:7143` through `https://10.0.2.2:7143`; IIS Express
  bound only to localhost is not reliably reachable from the emulator.

Permission matrix: `can_read_only` blocks every business action including
Export/View Detail; `can_delete` grants delete; all other business actions
require `can_add_edit`; `Load` is allowed once the menu is mapped. Empty or
blank `menuUniques` is denied for non-superadmin (fail-closed). Group `00`
bypasses menu mapping and all flags. Permission changes apply on the next API
request; the UI updates after refresh/navigation.

Typical controller structure (list endpoints are `POST` + `[FromBody]`, see
`backend-api-style.md`):

```csharp
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ExampleController : ControllerBase
{
    private readonly IExampleService _service;

    public ExampleController(IExampleService service) => _service = service;

    [HttpPost("list")]
    public async Task<IActionResult> GetList([FromBody] DataTableRequestDto request)
    {
        var result = await _service.GetListAsync(request);
        return Ok(ApiResponseFactory.Page(
            result.Data, request, result.TotalCount, "Items retrieved successfully"));
    }
}
```

## Authentication and authorization

- JWT access + refresh tokens; active sessions are checked by middleware.
- Idle timeout is server-enforced through `Jwt:IdleTimeoutMinutes` (default
  `15`). Authenticated API requests refresh `um_user_app_session.last_activity`
  (throttled writes); when idle time exceeds the configured limit, the session
  and refresh tokens are revoked and the next authenticated request or refresh
  returns `401`. Client-side timers/dialogs are UX only.
- `GET /api/auth/session-time` returns idle remaining seconds
  (`remainingSeconds` for compatibility, plus `idleRemainingSeconds` and
  `idleTimeoutMinutes`). It is not treated as user activity for idle reset.
- `ActiveSessionMiddleware` expires sessions whose session row is missing,
  whose `session_id` mismatches the token, or whose `last_activity` is
  null/older than the idle timeout; expiry runs before activity touch and
  revokes refresh tokens/clears login flags.
- `UserHub` and `SessionValidationHubFilter` validate the active flag
  (`is_login` + `session_id`) and session row on connect and hub events;
  revoked sessions are rejected/aborted. Refresh token rotation also rejects
  idle or missing sessions.
- Login, refresh, forgot-password, reset-password validation/reset, and
  first-login password change are anonymous endpoints.
- All other API endpoints require authentication unless explicitly reviewed.
- Administrator role code is `"00"`.
- `AuthController` handles login and token lifecycle; do not duplicate auth
  logic in UI services.
- Password reset uses `tb_password_reset_token` and `tb_email_outbox`; tokens
  are stored hashed and are single-use/expiring.
- Email provider secrets use `SecretProtector` AES-GCM (`enc:v2:`), remain
  readable from legacy `enc:v1:`, and are re-encrypted on save; tamper/wrong
  passphrase fails closed. Empty passphrase is rejected at startup and Protect
  throws.
- Outbox rows are claimed atomically (`UPDLOCK/READPAST`, status `Processing`,
  `claimed_by/claimed_at/locked_until`) before sending; retries follow
  `TRETRYMAX`; terminal `Sent`/`AdminFallback` rows have `body_html`/
  `body_text` scrubbed and `AdminFallback` never retains raw links/tokens;
  `last_error` is redacted.
- Sensitive values must never be logged or audited.

## Configuration and secrets

Primary files:

```text
Api/appsettings.json
Api/appsettings.Development.json
Web/wwwroot/appsettings.json
Web/wwwroot/appsettings.Development.json
App/Resources/Raw/appsettings.json
```

Important keys:

```text
AllowedHosts
ConnectionStrings:DefaultConnection
ConnectionStrings:AuditLogConnection
Jwt:*
Cors:AllowedOrigins
PasswordReset:PublicBaseUrl
Encryption:PassPhrase
Hsts:*
ReverseProxy:*
IpRateLimiting:*
```

Use generated tokens/configuration; never commit production secrets.
Development settings may contain local SQL credentials in a generated test
instance, but not in the framework source.

`Jwt:Secret` must be at least 64 bytes because signing uses HMAC-SHA512. The
generator supplies a random 64-byte Base64 secret. Do not leave the generated
placeholder or another short secret in a running app; it causes `IDX10653`
during token generation. Generate a replacement with 64 random bytes and keep
it only in environment/user secrets or local development settings.

Startup fails fast when `Encryption:PassPhrase` is missing/short, when
`Seed:Enabled=true` without `Seed:AdminPassword`, when `ReverseProxy:Enabled=true`
without a trusted proxy/network allowlist, or when production CORS origins are
empty/invalid. Keep `AllowedHosts` specific rather than `*`.

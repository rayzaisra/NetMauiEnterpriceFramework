using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Infrastructure.Data;

namespace __PROJECT__.Infrastructure.Services;

public class SecurityAlertService : ISecurityAlertService
{
    private static readonly string[] AuthPaths = ["/api/auth/login", "/api/auth/2fa/verify", "/api/auth/refresh", "/api/auth/forgot-password"];
    private static readonly Dictionary<string, DateTime> LastSentUtc = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Sync = new();
    private readonly __PROJECT__DbContext _db;
    private readonly AuditLogDbContext _auditDb;
    private readonly INotificationService _notificationService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly SecurityAlertOptions _options;

    public SecurityAlertService(
        __PROJECT__DbContext db,
        AuditLogDbContext auditDb,
        INotificationService notificationService,
        IUnitOfWork unitOfWork,
        IOptions<SecurityAlertOptions> options)
    {
        _db = db;
        _auditDb = auditDb;
        _notificationService = notificationService;
        _unitOfWork = unitOfWork;
        _options = options.Value;
    }

    public async Task EvaluateAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled) return;

        var now = DateTime.UtcNow;
        var windowStart = now.AddMinutes(-Math.Max(1, _options.WindowMinutes));
        var cooldownStart = now.AddMinutes(-Math.Max(1, _options.CooldownMinutes));

        var adminIds = await _unitOfWork.UmUserGroup.GetActiveAdministratorUserIdsAsync(cancellationToken);
        if (adminIds.Count == 0) return;

        async Task Notify(string key, string title, string message)
        {
            lock (Sync)
            {
                if (LastSentUtc.TryGetValue(key, out var last) && last >= cooldownStart)
                {
                    return;
                }

                LastSentUtc[key] = now;
            }

            foreach (var adminId in adminIds)
            {
                await _notificationService.CreateAsync(
                    adminId,
                    title,
                    message,
                    null,
                    Domain.Enums.NotificationTypeIds.SecurityAlert,
                    cancellationToken);
            }

            var provider = await _unitOfWork.EmailProviders.GetActiveProviderAsync(cancellationToken);
            if (provider != null)
            {
                var nowLocal = DateTime.Now;
                var queued = false;
                foreach (var adminId in adminIds)
                {
                    var admin = await _unitOfWork.UmUserApp.GetByIdAsync(adminId);
                    if (admin == null || string.IsNullOrWhiteSpace(admin.email))
                    {
                        continue;
                    }

                    await _unitOfWork.EmailOutbox.AddAsync(new tb_email_outbox
                    {
                        id = Guid.NewGuid(),
                        provider_type = provider.provider_type,
                        recipient = admin.email!,
                        subject = title,
                        body_html = $"<p>{System.Net.WebUtility.HtmlEncode(message)}</p>",
                        body_text = message,
                        reference_type = "SECURITY_ALERT",
                        reference_id = key,
                        status = "Pending",
                        next_attempt_at = DateTime.UtcNow,
                        created_date = nowLocal,
                    }, cancellationToken);
                    queued = true;
                }

                if (queued)
                {
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                }
            }
        }

        var authFailures = await _auditDb.tb_log_activity
            .CountAsync(l => l.created_date >= windowStart && (l.status_code == 401 || l.status_code == 429 || l.status_code == 400)
                && l.path != null
                && (l.path.StartsWith("/api/auth/login")
                    || l.path.StartsWith("/api/auth/2fa/verify")
                    || l.path.StartsWith("/api/auth/refresh")
                    || l.path.StartsWith("/api/auth/forgot-password")), cancellationToken);
        if (authFailures >= _options.AuthFailureThreshold)
            await Notify("auth", "Security alert: auth failures", $"Detected {authFailures} auth-related failures in the last {_options.WindowMinutes} minutes.");

        var clientErrors = await _auditDb.tb_log_activity
            .CountAsync(l => l.created_date >= windowStart && l.status_code >= 400 && l.status_code < 500, cancellationToken);
        if (clientErrors >= _options.ClientErrorThreshold)
            await Notify("4xx", "Security alert: client error spike", $"Detected {clientErrors} 4xx responses in the last {_options.WindowMinutes} minutes.");

        var serverErrors = await _auditDb.tb_log_activity
            .CountAsync(l => l.created_date >= windowStart && l.status_code >= 500, cancellationToken);
        if (serverErrors >= _options.ServerErrorThreshold)
            await Notify("5xx", "Security alert: server errors", $"Detected {serverErrors} 5xx responses in the last {_options.WindowMinutes} minutes.");

        var sensitiveAudit = await _auditDb.tb_audit_trail
            .CountAsync(a => a.created_date >= windowStart && a.entity != null &&
                (a.entity.Contains("User") || a.entity.Contains("Menu") || a.entity.Contains("Group") || a.entity.Contains("Role") || a.entity.Contains("Parameter") || a.entity.Contains("ScreenMenu") || a.entity.Contains("EmailProvider")), cancellationToken);
        if (sensitiveAudit >= _options.SensitiveAuditThreshold)
            await Notify("audit", "Security alert: sensitive changes", $"Detected {sensitiveAudit} sensitive audit events in the last {_options.WindowMinutes} minutes.");

        var emailFailures = await _db.tb_email_outbox
            .CountAsync(e => e.created_date >= windowStart && (e.status == "Failed" || e.status == "AdminFallback"), cancellationToken);
        if (emailFailures >= _options.EmailFailureThreshold)
            await Notify("email", "Security alert: email delivery failures", $"Detected {emailFailures} failed/fallback email outbox records in the last {_options.WindowMinutes} minutes.");

        var exportRequests = await _auditDb.tb_log_activity
            .CountAsync(l => l.created_date >= windowStart && l.path != null && l.path.StartsWith("/api/export"), cancellationToken);
        if (exportRequests >= _options.ExportRequestThreshold)
            await Notify("export", "Security alert: export volume", $"Detected {exportRequests} export requests in the last {_options.WindowMinutes} minutes.");

    }
}

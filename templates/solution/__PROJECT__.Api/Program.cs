using System.Net;
using System.Text;
using System.Text.Json;

using AspNetCoreRateLimit;

using Hangfire;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

using QuestPDF.Infrastructure;

using Serilog;

using Fido2NetLib;
using __PROJECT__.Api.Filters;
using __PROJECT__.Api.Hubs;
using __PROJECT__.Api.Services;
using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Application.Interfaces.Queries;
using __PROJECT__.Application.Interfaces.Repositories;
using __PROJECT__.Application.Services;
using __PROJECT__.Infrastructure;
using __PROJECT__.Infrastructure.Data;
using __PROJECT__.Infrastructure.Identity;
using __PROJECT__.Infrastructure.Options;
using __PROJECT__.Infrastructure.Queries;
using __PROJECT__.Infrastructure.Repositories.Auth;
using __PROJECT__.Infrastructure.Repositories.Management;
using __PROJECT__.Infrastructure.Services;
using __PROJECT__.Domain.Enums;

var builder = WebApplication.CreateBuilder(args);
var seedOnly = args.Contains("--seed-only", StringComparer.OrdinalIgnoreCase);
var seedEnabled = bool.TryParse(builder.Configuration["Seed:Enabled"], out var seedEnabledValue)
    && seedEnabledValue;
var seedAdminPassword = builder.Configuration["Seed:AdminPassword"];
if (seedEnabled && string.IsNullOrWhiteSpace(seedAdminPassword))
{
    throw new InvalidOperationException(
        "Seed:AdminPassword is required when Seed:Enabled is true.");
}

var encryptionPassphrase = builder.Configuration["Encryption:PassPhrase"];
if (string.IsNullOrWhiteSpace(encryptionPassphrase) || encryptionPassphrase.Trim().Length < 16)
{
    throw new InvalidOperationException(
        "Encryption:PassPhrase is required and must be at least 16 characters long.");
}

var browserBindingSigningKey = builder.Configuration["BrowserBinding:SigningKey"];
if (string.IsNullOrWhiteSpace(browserBindingSigningKey) || browserBindingSigningKey.Trim().Length < 32)
{
    throw new InvalidOperationException(
        "BrowserBinding:SigningKey is required and must be at least 32 characters long.");
}

builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 2 * 1024 * 1024;
});
QuestPDF.Settings.License = LicenseType.Community;

builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());

builder.Services.AddControllers();
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var errors = context.ModelState
            .Where(entry => entry.Value?.Errors.Count > 0)
            .SelectMany(entry => entry.Value!.Errors.Select(error =>
            {
                var isBodyParseError = string.Equals(entry.Key, "$", StringComparison.Ordinal)
                    || error.ErrorMessage?.Contains("Path:", StringComparison.Ordinal) == true
                    || error.ErrorMessage?.Contains("LineNumber", StringComparison.Ordinal) == true;
                return new ApiError
                {
                    Field = entry.Key ?? string.Empty,
                    Message = string.IsNullOrWhiteSpace(error.ErrorMessage) || error.Exception != null || isBodyParseError
                        ? "Invalid value."
                        : error.ErrorMessage,
                };
            }))
            .Take(100)
            .ToList();
        if (errors.Count == 0)
        {
            errors.Add(new ApiError { Field = string.Empty, Message = "Invalid request." });
        }

        return new BadRequestObjectResult(new ApiResponse<string>
        {
            Success = false,
            Message = "Validation failed.",
            Code = Const.ERROR_CODE,
            Errors = errors,
        });
    };
});
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 10 * 1024 * 1024;
});
builder.Services.AddRequestTimeouts(options =>
{
    options.DefaultPolicy = new RequestTimeoutPolicy
    {
        Timeout = TimeSpan.FromSeconds(120),
        TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
        WriteTimeoutResponse = async context =>
        {
            context.Response.ContentType = "application/json";
            var timeoutResponse = new ApiResponse<string>
            {
                Success = false,
                Message = "The request timed out.",
                Code = Const.ERROR_CODE,
                Errors = new List<ApiError>
                {
                    new() { Field = string.Empty, Message = "Request timed out." },
                },
            };
            await context.Response.WriteAsync(JsonSerializer.Serialize(
                timeoutResponse,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        },
    };
});
builder.Services.AddSingleton<SessionValidationHubFilter>();
builder.Services.AddSignalR(options => options.AddFilter<SessionValidationHubFilter>());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "__PROJECT__ API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "Enter JWT with Bearer prefix",
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer",
    });
});

var defaultConnection = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");
var auditConnection = builder.Configuration.GetConnectionString("AuditLogConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:AuditLogConnection is not configured.");

builder.Services.AddDbContext<__PROJECT__DbContext>(options => options.UseSqlServer(defaultConnection));
builder.Services.AddDbContext<AuditLogDbContext>(options => options.UseSqlServer(auditConnection));

builder.Services.Configure<ExportOptions>(
    builder.Configuration.GetSection(ExportOptions.SectionName));
builder.Services.Configure<DynamicOptions>(
    builder.Configuration.GetSection(DynamicOptions.SectionName));
builder.Services.Configure<SecurityAlertOptions>(
    builder.Configuration.GetSection("SecurityAlerts"));
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<IExportJobRepository, ExportJobRepository>();
builder.Services.AddScoped<IIdempotencyKeyRepository, IdempotencyKeyRepository>();
builder.Services.AddScoped<IdempotencyFilter>();
builder.Services.AddScoped<IExportJobService, ExportJobService>();
builder.Services.AddScoped<IUmUserAppRepository, UmUserAppRepository>();
builder.Services.AddScoped<IUmUserGroupRepository, UmUserGroupRepository>();
builder.Services.AddScoped<IUmUserAppFlagRepository, UmUserAppFlagRepository>();
builder.Services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
builder.Services.AddScoped<IUmUserPasswordHistoryRepository, UmUserPasswordHistoryRepository>();
builder.Services.AddScoped<ISecurityPolicyProvider, SecurityPolicyProvider>();
builder.Services.AddScoped<IPasswordHistoryService, PasswordHistoryService>();
builder.Services.AddScoped<IAccountActivationService, AccountActivationService>();
builder.Services.AddScoped<IAdminOneTimeLinkService, AdminOneTimeLinkService>();
builder.Services.AddScoped<ISecurityAlertService, SecurityAlertService>();
builder.Services.AddHostedService<SecurityAlertHostedService>();
builder.Services.AddSingleton<IBrowserIdentityService, BrowserIdentityService>();
builder.Services.AddScoped<BrowserIdentityContext>();
builder.Services.AddScoped<IPasskeyService, PasskeyService>();
builder.Services.AddSingleton<IFido2>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var origins = config.GetSection("WebAuthn:Origins").Get<HashSet<string>>() ?? new HashSet<string> { "https://localhost:44353" };
    return new Fido2(new Fido2Configuration
    {
        ServerDomain = config["WebAuthn:ServerDomain"] ?? "localhost",
        ServerName = config["WebAuthn:ServerName"] ?? "__PROJECT__",
        Origins = origins,
        TimestampDriftTolerance = 300000
    });
});
builder.Services.AddScoped<IBrowserIdentityContext>(sp => sp.GetRequiredService<BrowserIdentityContext>());
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IMenuService, MenuService>();
builder.Services.AddScoped<IMenuManagementService, MenuManagementService>();
builder.Services.AddScoped<IUserManagementService, UserManagementService>();
builder.Services.AddScoped<IGroupManagementService, GroupManagementService>();
builder.Services.AddScoped<IRoleManagementService, RoleManagementService>();
builder.Services.AddScoped<IGroupQueryService, GroupQueryService>();
builder.Services.AddScoped<IRoleQueryService, RoleQueryService>();
builder.Services.AddScoped<IUserQueryService, UserQueryService>();
builder.Services.AddScoped<IMenuQueryService, MenuQueryService>();
builder.Services.AddScoped<IScreenMenuQueryService, ScreenMenuQueryService>();
builder.Services.AddScoped<IApprovalQueryService, ApprovalQueryService>();
builder.Services.AddScoped<INotificationQueryService, NotificationQueryService>();
builder.Services.AddScoped<IEmailProviderQueryService, EmailProviderQueryService>();
builder.Services.AddScoped<IParameterStagingService, ParameterStagingService>();
builder.Services.AddScoped<IApprovalService, ApprovalService>();
builder.Services.AddScoped<IParameterEngineService, ParameterEngineService>();
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<IDynamicEngineService, DynamicEngineService>();
builder.Services.AddScoped<IScreenMenuEditorService, ScreenMenuEditorService>();
builder.Services.AddScoped<IUserSessionNotifier, UserSessionNotifier>();
builder.Services.AddScoped<IErrorLogService, ErrorLogService>();
builder.Services.Configure<ApiActivityLogOptions>(
    builder.Configuration.GetSection(ApiActivityLogOptions.SectionName));
builder.Services.AddSingleton<ApiActivityLogQueue>();
builder.Services.AddSingleton<IApiActivityLogQueue>(
    services => services.GetRequiredService<ApiActivityLogQueue>());
builder.Services.AddHostedService<ApiActivityLogWriter>();
builder.Services.AddHostedService<ExportJobCleanupService>();
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.AddScoped<IEmailProviderService, EmailProviderService>();
builder.Services.AddScoped<IDashboardWidgetService, DashboardWidgetService>();
builder.Services.AddScoped<EmailOutboxProcessor>();
builder.Services.AddScoped<INotificationPusher, SignalRNotificationPusher>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<ExcelExportJob>();
builder.Services.AddScoped<PdfExportJob>();
builder.Services.AddScoped<ManagementExportJob>();
builder.Services.AddScoped<IDropDownService, DropDownQueryService>();
builder.Services.AddScoped<IJWTService, JwtTokenService>();
builder.Services.AddScoped<IPasswordHasherService, PasswordHasherService>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();

var jwtSecret = builder.Configuration["Jwt:Secret"]
    ?? throw new InvalidOperationException("Jwt:Secret is not configured.");
var jwtSecretBytes = Encoding.UTF8.GetByteCount(jwtSecret);
if (jwtSecretBytes < 64)
{
    throw new InvalidOperationException(
        $"Jwt:Secret must be at least 64 bytes (512 bits) for HS512; configured value is {jwtSecretBytes} bytes. "
        + "Generate a new secret with at least 64 random bytes.");
}

var jwtKey = Encoding.UTF8.GetBytes(jwtSecret);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        options.SaveToken = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(jwtKey),
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha512 },
            RequireExpirationTime = true,
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken)
                    && context.Request.Path.StartsWithSegments("/userHub", StringComparison.OrdinalIgnoreCase))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            },
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

builder.Services.AddMemoryCache();
var distributedRateLimitEnabled = builder.Configuration.GetValue<bool>(
    "IpRateLimiting:DistributedStore:Enabled");
builder.Services.AddInMemoryRateLimiting();
if (distributedRateLimitEnabled)
{
    builder.Services.AddSingleton<IRateLimitCounterStore, RateLimitCounterStore>();
    builder.Services.AddHostedService<RateLimitCounterCleanupService>();
}
builder.Services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();
builder.Services.Configure<IpRateLimitOptions>(options =>
{
    builder.Configuration.GetSection("IpRateLimiting").Bind(options);
    options.RealIpHeader = string.Empty;
    options.ClientIdHeader = string.Empty;

    var quotaResponse = new ApiResponse<string>
    {
        Success = false,
        Message = "Too many requests. Please try again later.",
        Code = Const.ERROR_CODE,
        Errors = new List<ApiError>
        {
            new() { Field = string.Empty, Message = "Rate limit exceeded." },
        },
    };
    var quotaJson = JsonSerializer.Serialize(
        quotaResponse,
        new JsonSerializerOptions(JsonSerializerDefaults.Web));
    options.QuotaExceededResponse = new QuotaExceededResponse
    {
        ContentType = "application/json",
        StatusCode = options.HttpStatusCode > 0
            ? options.HttpStatusCode
            : StatusCodes.Status429TooManyRequests,
        // AspNetCoreRateLimit runs string.Format over Content; escape JSON braces.
        Content = quotaJson.Replace("{", "{{").Replace("}", "}}"),
    };
});

var reverseProxyEnabled = builder.Configuration.GetValue<bool>("ReverseProxy:Enabled");
if (reverseProxyEnabled)
{
    var knownProxies = builder.Configuration
        .GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? Array.Empty<string>();
    var knownNetworks = builder.Configuration
        .GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? Array.Empty<string>();
    if (knownProxies.Length == 0 && knownNetworks.Length == 0)
    {
        throw new InvalidOperationException(
            "ReverseProxy:KnownProxies or ReverseProxy:KnownNetworks must be configured when ReverseProxy:Enabled is true.");
    }

    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = builder.Configuration.GetValue<int?>("ReverseProxy:ForwardLimit") ?? 1;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in knownProxies)
        {
            if (!IPAddress.TryParse(proxy, out var address))
            {
                throw new InvalidOperationException(
                    $"ReverseProxy:KnownProxies contains an invalid IP address: '{proxy}'.");
            }
            options.KnownProxies.Add(address);
        }
        foreach (var network in knownNetworks)
        {
            if (!System.Net.IPNetwork.TryParse(network, out var parsed))
            {
                throw new InvalidOperationException(
                    $"ReverseProxy:KnownNetworks contains an invalid CIDR network: '{network}'.");
            }
            options.KnownIPNetworks.Add(parsed);
        }
    });
}

builder.Services.Configure<HstsOptions>(options =>
{
    var maxAgeDays = builder.Configuration.GetValue<int?>("Hsts:MaxAgeDays") ?? 365;
    options.MaxAge = TimeSpan.FromDays(Math.Max(1, maxAgeDays));
    options.IncludeSubDomains = builder.Configuration.GetValue<bool?>("Hsts:IncludeSubDomains") ?? true;
});

builder.Services.AddHangfire(config => config.UseSqlServerStorage(defaultConnection));
builder.Services.AddHangfireServer();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
if (!builder.Environment.IsDevelopment()
    && (allowedOrigins.Length == 0
        || allowedOrigins.Any(origin =>
            string.IsNullOrWhiteSpace(origin)
            || !Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))))
{
    throw new InvalidOperationException(
        "Cors:AllowedOrigins must contain at least one valid absolute http/https origin outside Development.");
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("AppClient", policy =>
    {
        if (builder.Environment.IsDevelopment())
        {
            policy
                .SetIsOriginAllowed(origin =>
                {
                    if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                    {
                        return false;
                    }

                    return uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                        || uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                        || uri.Host.Equals("::1", StringComparison.OrdinalIgnoreCase);
                })
                .AllowCredentials()
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
        else
        {
            policy.WithOrigins(allowedOrigins).AllowCredentials().AllowAnyHeader().AllowAnyMethod();
        }
    });
});

var app = builder.Build();

if (app.Environment.IsDevelopment() || seedOnly)
{
    using var scope = app.Services.CreateScope();
    var services = scope.ServiceProvider;
    var db = services.GetRequiredService<__PROJECT__DbContext>();
    var auditDb = services.GetRequiredService<AuditLogDbContext>();

    await db.Database.MigrateAsync();
    await auditDb.Database.MigrateAsync();
    await SynonymSeeder.EnsureAsync(db, auditConnection);

    if (seedEnabled)
    {
        var passwordHasher = services.GetRequiredService<IPasswordHasherService>();
        await DbInitializer.SeedAsync(
            db,
            passwordHasher,
            builder.Configuration["Seed:AdminUser"] ?? "admin",
            seedAdminPassword!,
            builder.Configuration["Seed:AdminName"] ?? "Administrator",
            builder.Configuration["Seed:AdminEmail"] ?? "admin@example.com");
    }

    if (seedOnly)
    {
        return;
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseSerilogRequestLogging();
app.UseMiddleware<ApiExceptionMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
if (reverseProxyEnabled)
{
    app.UseForwardedHeaders();
}
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}
app.UseHttpsRedirection();
app.UseRouting();
app.UseRequestTimeouts();
app.Use(async (context, next) =>
{
    context.Items[ApiExceptionMiddleware.RequestTimeoutTokenItemKey] =
        context.Features.Get<IHttpRequestTimeoutFeature>()?.RequestTimeoutToken ?? context.RequestAborted;
    await next();
});
app.UseCors("AppClient");
app.UseAuthentication();
app.UseMiddleware<ApiActivityMiddleware>();
app.UseIpRateLimiting();
app.UseMiddleware<ActiveSessionMiddleware>();
app.UseMiddleware<PasswordChangeRequiredMiddleware>();
app.UseAuthorization();
app.UseWebSockets();

if (app.Environment.IsDevelopment())
{
    app.UseHangfireDashboard();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapHub<UserHub>("/userHub");
app.MapControllers();
var recurringJobs = app.Services.GetRequiredService<IRecurringJobManager>();
recurringJobs.AddOrUpdate<EmailOutboxProcessor>(
    "email-outbox",
    job => job.ProcessPendingAsync(),
    "*/1 * * * *");
app.Run();

public partial class Program
{
}

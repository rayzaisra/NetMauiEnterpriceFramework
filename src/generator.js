'use strict';

const fs = require('fs-extra');
const path = require('path');
const crypto = require('crypto');
const pc = require('picocolors');
const { ensureDatabases, buildSolution, seedDatabase, deployProcedures, runDotnet } = require('./db');

const TEMPLATE_DIR = path.join(__dirname, '..', 'templates', 'solution');

const TEXT_EXTENSIONS = new Set([
  '.cs', '.razor', '.csproj', '.sln', '.slnx', '.json', '.html', '.css',
  '.js', '.ts', '.md', '.sql', '.xml', '.config', '.props', '.targets',
  '.yml', '.yaml', '.txt', '.env', '.example', '.gitignore', '.xaml',
  '.http', '.manifest', '.appxmanifest', '.plist', '.resx', '.svg', '.user',
]);

function isTextFile(file) {
  return TEXT_EXTENSIONS.has(path.extname(file).toLowerCase()) || path.basename(file) === '.gitignore';
}

function buildTokens(spec) {
  const appIdName = spec.projectName.toLowerCase().replace(/[^a-z0-9]/g, '') || 'app';
  return {
    __PROJECT__: spec.projectName,
    __ROOT_NAMESPACE__: spec.projectName,
    __DB_NAME__: spec.dbName,
    __AUDIT_DB_NAME__: spec.auditDbName,
    __SQL_SERVER__: spec.server,
    __SQL_USER__: spec.dbUser || '',
    __SQL_PASSWORD__: spec.dbPassword || '',
    __JWT_SECRET__: crypto.randomBytes(64).toString('base64'),
    __ENCRYPTION_PASSPHRASE__: crypto.randomBytes(24).toString('base64'),
    __BROWSER_BINDING_SIGNING_KEY__: crypto.randomBytes(48).toString('base64'),
    __API_URL__: spec.apiUrl || 'https://localhost:7143',
    __WEB_URL__: spec.webUrl || 'https://localhost:44353',
    __ADMIN_USER__: spec.adminUser,
    __ADMIN_PASSWORD__: spec.adminPassword || '',
    __ADMIN_NAME__: spec.adminName,
    __ADMIN_EMAIL__: spec.adminEmail,
    __BRAND_NAME__: spec.projectName,
    __THEME_STYLE__: spec.themeStyle || 'neo',
    __THEME_PALETTE__: spec.themePalette || 'default',
    __APP_ID__: `com.companyname.${appIdName}.app`,
  };
}

function replaceContent(content, tokens) {
  let result = content;
  for (const [token, value] of Object.entries(tokens)) {
    result = result.split(token).join(value);
  }
  return result;
}

async function replaceTokensInTree(root, tokens) {
  const entries = await fs.readdir(root, { withFileTypes: true });

  for (const entry of entries) {
    const fullPath = path.join(root, entry.name);

    if (entry.isDirectory()) {
      const renamed = path.join(root, replaceContent(entry.name, tokens));
      if (renamed !== fullPath) await fs.move(fullPath, renamed, { overwrite: false });
      await replaceTokensInTree(renamed, tokens);
      continue;
    }

    if (entry.isFile() && isTextFile(fullPath)) {
      const content = await fs.readFile(fullPath, 'utf8');
      const replaced = replaceContent(content, tokens);
      if (replaced !== content) await fs.writeFile(fullPath, replaced, 'utf8');
    }

    const renamed = path.join(root, replaceContent(entry.name, tokens));
    if (renamed !== fullPath) await fs.move(fullPath, renamed, { overwrite: false });
  }
}

async function readExistingSecrets(outputDir, projectName) {
  const apiSettingsPath = path.join(outputDir, `${projectName}.Api`, 'appsettings.Development.json');
  try {
    if (!(await fs.pathExists(apiSettingsPath))) return null;
    const json = JSON.parse(await fs.readFile(apiSettingsPath, 'utf8'));
    return {
      jwtSecret: json?.Jwt?.Secret,
      encryptionPassphrase: json?.Encryption?.PassPhrase,
      browserBindingSigningKey: json?.BrowserBinding?.SigningKey,
    };
  } catch {
    return null;
  }
}

async function writeDevelopmentSettings(spec, outputDir, preservedSecrets = null) {
  const apiDir = path.join(outputDir, `${spec.projectName}.Api`);
  const quote = (value) => `"${String(value).replace(/"/g, '""')}"`;
  const connection = (database) =>
    `Server=${spec.server};Database=${database};User Id=${spec.dbUser};Password=${quote(spec.dbPassword)};TrustServerCertificate=True;Encrypt=False`;

  const settings = {
    ConnectionStrings: {
      DefaultConnection: connection(spec.dbName),
      AuditLogConnection: connection(spec.auditDbName),
    },
    Seed: {
      Enabled: !spec.skipSeed,
      AdminUser: spec.adminUser,
      AdminPassword: spec.adminPassword,
      AdminName: spec.adminName,
      AdminEmail: spec.adminEmail,
    },
    Jwt: {
      Secret: preservedSecrets?.jwtSecret || crypto.randomBytes(64).toString('base64'),
      Issuer: 'https://localhost:7143',
      Audience: 'https://localhost:44353',
    },
    Encryption: {
      PassPhrase: preservedSecrets?.encryptionPassphrase || crypto.randomBytes(24).toString('base64'),
    },
    BrowserBinding: {
      SigningKey: preservedSecrets?.browserBindingSigningKey || crypto.randomBytes(48).toString('base64'),
    },
    Logging: {
      LogLevel: {
        Default: 'Information',
        'Microsoft.AspNetCore': 'Warning',
      },
    },
  };

  await fs.writeFile(
    path.join(apiDir, 'appsettings.Development.json'),
    `${JSON.stringify(settings, null, 2)}\n`,
    'utf8'
  );
}

async function copyLogo(spec, outputDir) {
  if (!spec.logoPath) return;

  const ext = path.extname(spec.logoPath).toLowerCase();
  const targetDir = path.join(outputDir, `${spec.projectName}.Shared`, 'wwwroot', 'images');
  const targetFile = path.join(targetDir, `logo${ext}`);

  await fs.ensureDir(targetDir);
  await fs.copy(spec.logoPath, targetFile, { overwrite: true });
  console.log(pc.gray(`  logo         -> ${path.relative(outputDir, targetFile)}`));
}

async function removeMauiProject(spec, outputDir) {
  const appName = `${spec.projectName}.App`;
  const appDir = path.join(outputDir, appName);
  await fs.remove(appDir);

  const solutionFile = path.join(outputDir, `${spec.projectName}.sln`);
  if (!(await fs.pathExists(solutionFile))) return;

  let content = await fs.readFile(solutionFile, 'utf8');
  const projectPattern = new RegExp(
    `Project\\("\\{[^}]+\\}"\\) = "${appName}", "${appName}\\\\${appName}\\.csproj", "\\{([^}]+)\\}"\\r?\\nEndProject\\r?\\n`,
    'i'
  );
  const match = content.match(projectPattern);
  if (!match) return;

  const guid = match[1];
  content = content.replace(projectPattern, '');
  content = content
    .split(/\r?\n/)
    .filter((line) => !line.includes(guid))
    .join('\n');
  await fs.writeFile(solutionFile, content, 'utf8');
  console.log(pc.gray('  maui         -> removed (--no-maui)'));
}

async function addTestProject(spec, outputDir) {
  const testsName = `${spec.projectName}.Tests`;
  const testsDir = path.join(outputDir, testsName);
  await fs.ensureDir(testsDir);

  await fs.writeFile(
    path.join(testsDir, `${testsName}.csproj`),
    `<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="coverlet.collector" Version="6.0.4" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\\${spec.projectName}.Application\\${spec.projectName}.Application.csproj" />
    <ProjectReference Include="..\\${spec.projectName}.Infrastructure\\${spec.projectName}.Infrastructure.csproj" />
  </ItemGroup>

  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>

</Project>
`,
    'utf8'
  );

  await fs.writeFile(
    path.join(testsDir, 'PasswordHasherTests.cs'),
    `using __PROJECT__.Infrastructure.Identity;

namespace __PROJECT__.Tests;

public class PasswordHasherTests
{
    [Fact]
    public void HashPassword_ThenValidate_Succeeds()
    {
        var hasher = new PasswordHasherService();
        var hash = hasher.HashPassword("Test#12345");

        Assert.True(hasher.ValidatePassword("Test#12345", hash));
    }

    [Fact]
    public void ValidatePassword_WrongPassword_Fails()
    {
        var hasher = new PasswordHasherService();
        var hash = hasher.HashPassword("Test#12345");

        Assert.False(hasher.ValidatePassword("Wrong#12345", hash));
    }
}
`.split('__PROJECT__').join(spec.projectName),
    'utf8'
  );

  await fs.writeFile(
    path.join(testsDir, 'AuthIdleTimeoutTests.cs'),
    `using System.Security.Claims;

using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.DTOs.Auth;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Exceptions;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Application.Interfaces.Repositories;
using __PROJECT__.Application.Services;
using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Tests;

public class AuthIdleTimeoutTests
{
    [Fact]
    public async Task GetSessionTimeRemainingAsync_ReturnsIdleRemaining()
    {
        var sessionRepo = new FakeSessionRepository(new um_user_app_session
        {
            user_id = "user-1",
            session_id = "session-1",
            last_activity = DateTime.UtcNow.AddMinutes(-5),
        });
        var service = CreateService(sessionRepo: sessionRepo, idleTimeoutMinutes: 15);

        var result = await service.GetSessionTimeRemainingAsync("user-1");

        Assert.InRange(result.IdleRemainingSeconds, 9 * 60, 10 * 60 + 1);
        Assert.Equal(result.IdleRemainingSeconds, result.RemainingSeconds);
        Assert.Equal(15, result.IdleTimeoutMinutes);
    }

    [Fact]
    public async Task RefreshTokenAsync_Throws_WhenIdleExpired()
    {
        var refreshRepo = new FakeRefreshTokenRepository(new um_user_refresh_token
        {
            id = 1,
            user_id = "user-1",
            refresh_token = Hash("refresh-token"),
            expiry_date = DateTime.UtcNow.AddHours(1),
            is_revoked = false,
            remember_me = false,
        });
        var userRepo = new FakeUserRepository(new um_user_app
        {
            user_id = "user-1",
            isActive = true,
            isDeleted = false,
        });
        var flagRepo = new FakeUserFlagRepository(new um_user_app_flag
        {
            user_id = "user-1",
            is_login = true,
            session_id = "session-1",
        });
        var sessionRepo = new FakeSessionRepository(new um_user_app_session
        {
            user_id = "user-1",
            session_id = "session-1",
            last_activity = DateTime.UtcNow.AddMinutes(-30),
        });
        var service = CreateService(
            refreshRepo: refreshRepo,
            userRepo: userRepo,
            flagRepo: flagRepo,
            sessionRepo: sessionRepo,
            idleTimeoutMinutes: 15);

        var ex = await Assert.ThrowsAsync<AuthenticationException>(() => service.RefreshTokenAsync("refresh-token"));

        Assert.Contains("inactivity", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(refreshRepo.StoredToken!.is_revoked);
        Assert.False(flagRepo.Flag!.is_login);
        Assert.Null(flagRepo.Flag.session_id);
        Assert.True(sessionRepo.RemovedUserId == "user-1");
    }

    [Fact]
    public async Task RefreshTokenAsync_Succeeds_WhenIdleActive()
    {
        var refreshRepo = new FakeRefreshTokenRepository(new um_user_refresh_token
        {
            id = 1,
            user_id = "user-1",
            refresh_token = Hash("refresh-token"),
            expiry_date = DateTime.UtcNow.AddHours(1),
            is_revoked = false,
            remember_me = true,
        });
        var userRepo = new FakeUserRepository(new um_user_app
        {
            user_id = "user-1",
            full_name = "Test User",
            isActive = true,
            isDeleted = false,
        });
        var flagRepo = new FakeUserFlagRepository(new um_user_app_flag
        {
            user_id = "user-1",
            is_login = true,
            session_id = "session-1",
        });
        var sessionRepo = new FakeSessionRepository(new um_user_app_session
        {
            user_id = "user-1",
            session_id = "session-1",
            last_activity = DateTime.UtcNow.AddMinutes(-1),
        });
        var groupRepo = new FakeUserGroupRepository(new um_user_group
        {
            user_id = "user-1",
            group_id = "ADMIN",
        });
        var service = CreateService(
            refreshRepo: refreshRepo,
            userRepo: userRepo,
            flagRepo: flagRepo,
            sessionRepo: sessionRepo,
            userGroupRepo: groupRepo,
            idleTimeoutMinutes: 15);

        var result = await service.RefreshTokenAsync("refresh-token");

        Assert.Equal("access-token", result.AccessToken);
        Assert.Equal("new-refresh-token", result.RefreshToken);
        Assert.True(refreshRepo.StoredToken!.is_revoked);
        Assert.NotNull(refreshRepo.AddedToken);
        Assert.Equal("user-1", sessionRepo.LastUpsertUserId);
    }

    private static AuthService CreateService(
        FakeRefreshTokenRepository? refreshRepo = null,
        FakeUserRepository? userRepo = null,
        FakeUserFlagRepository? flagRepo = null,
        FakeSessionRepository? sessionRepo = null,
        FakeUserGroupRepository? userGroupRepo = null,
        int idleTimeoutMinutes = 15)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:IdleTimeoutMinutes"] = idleTimeoutMinutes.ToString(),
                ["Jwt:AccessTokenExpirationMinutes"] = "15",
                ["Jwt:RememberMeExpirationDays"] = "30",
                ["Jwt:SessionRefreshTokenHours"] = "12",
            })
            .Build();

        var uow = new FakeUnitOfWork(
            refreshRepo ?? new FakeRefreshTokenRepository(null),
            userRepo ?? new FakeUserRepository(null),
            flagRepo ?? new FakeUserFlagRepository(null),
            sessionRepo ?? new FakeSessionRepository(null),
            userGroupRepo ?? new FakeUserGroupRepository(null));

        return new AuthService(
            uow,
            new FakeJwtService(),
            new FakePasswordHasher(),
            new FakeCurrentUserService(),
            configuration,
            new FakeSessionNotifier(),
            new FakeSecurityPolicyProvider(),
            new FakePasswordHistoryService());
    }

    private static string Hash(string value)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value));
        return Convert.ToBase64String(bytes);
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public FakeUnitOfWork(
            FakeRefreshTokenRepository refreshTokens,
            FakeUserRepository users,
            FakeUserFlagRepository flags,
            FakeSessionRepository sessions,
            FakeUserGroupRepository groups)
        {
            RefreshTokens = refreshTokens;
            UmUserApp = users;
            UmUserAppFlag = flags;
            UmUserAppSession = sessions;
            UmUserGroup = groups;
        }

        public IUmUserAppRepository UmUserApp { get; }
        public IUmUserGroupRepository UmUserGroup { get; }
        public IUmUserAppFlagRepository UmUserAppFlag { get; }
        public IUmUserAppSessionRepository UmUserAppSession { get; }
        public IRefreshTokenRepository RefreshTokens { get; }
        public IUmGroupAppRepository UmGroupApp => throw new NotImplementedException();
        public ITempGroupAppPendingRepository TempGroupAppPending => throw new NotImplementedException();
        public ITempUserAppPendingRepository TempUserAppPending => throw new NotImplementedException();
        public IUmMenuRepository Menus => throw new NotImplementedException();
        public IUmGroupMenuRepository GroupMenus => throw new NotImplementedException();
        public IParameterStagingRepository ParameterStaging => throw new NotImplementedException();
        public IScreenMenuRepository ScreenMenus => throw new NotImplementedException();
        public IPasswordResetTokenRepository PasswordResetTokens => throw new NotImplementedException();
        public IEmailTemplateRepository EmailTemplates => throw new NotImplementedException();
        public IEmailOutboxRepository EmailOutbox => throw new NotImplementedException();
        public ITbNotificationRepository Notifications => throw new NotImplementedException();
        public IRfNotificationTypeRepository NotificationTypes => throw new NotImplementedException();
        public IEmailProviderRepository EmailProviders => throw new NotImplementedException();
        public IRfDefaultValueRepository DefaultValues => throw new NotImplementedException();
        public IUmUserPasswordHistoryRepository UserPasswordHistory => new FakeUserPasswordHistoryRepository();
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IUnitOfWorkTransaction>(new FakeTransaction());
    }

    private sealed class FakeTransaction : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeRefreshTokenRepository : IRefreshTokenRepository
    {
        public FakeRefreshTokenRepository(um_user_refresh_token? token) => StoredToken = token;
        public um_user_refresh_token? StoredToken { get; }
        public um_user_refresh_token? AddedToken { get; private set; }
        public Task<um_user_refresh_token?> GetByTokenHashAsync(string tokenHash)
            => Task.FromResult(StoredToken?.refresh_token == tokenHash ? StoredToken : null);
        public Task AddAsync(um_user_refresh_token entity) { AddedToken = entity; return Task.CompletedTask; }
        public Task UpdateAsync(um_user_refresh_token entity) => Task.CompletedTask;
        public Task RevokeAllUserTokensAsync(string userId)
        {
            if (StoredToken != null && StoredToken.user_id == userId)
            {
                StoredToken.is_revoked = true;
            }
            return Task.CompletedTask;
        }
        public Task<bool> TryRevokeAsync(
            int tokenId,
            DateTime revokedAt,
            string? revokedBy,
            string? revokedReason,
            CancellationToken cancellationToken = default)
        {
            if (StoredToken == null || StoredToken.id != tokenId || StoredToken.is_revoked)
            {
                return Task.FromResult(false);
            }
            StoredToken.is_revoked = true;
            StoredToken.modifiedDate = revokedAt;
            StoredToken.revoked_by = revokedBy;
            StoredToken.revoked_reason = revokedReason;
            return Task.FromResult(true);
        }
        public Task<int> RevokeAllActiveForReuseAsync(
            string userId,
            DateTime revokedAt,
            string? revokedBy,
            string? revokedReason,
            CancellationToken cancellationToken = default)
        {
            if (StoredToken == null || StoredToken.user_id != userId || StoredToken.is_revoked)
            {
                return Task.FromResult(0);
            }
            StoredToken.is_revoked = true;
            StoredToken.modifiedDate = revokedAt;
            StoredToken.revoked_by = revokedBy;
            StoredToken.revoked_reason = revokedReason;
            return Task.FromResult(1);
        }
    }

    private sealed class FakeUserRepository : IUmUserAppRepository
    {
        private readonly um_user_app? _user;
        public FakeUserRepository(um_user_app? user) => _user = user;
        public Task<um_user_app?> GetByIdAsync(string userId) => Task.FromResult(_user?.user_id == userId ? _user : null);
        public Task<um_user_app?> FindByIdOrEmailAsync(string identifier, CancellationToken cancellationToken = default) => Task.FromResult<um_user_app?>(null);
        public Task<um_user_app?> GetActiveByIdAsync(string userId, CancellationToken cancellationToken = default) => Task.FromResult<um_user_app?>(null);
        public Task<bool> ExistsAnyAsync(string userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> ExistsActiveAsync(string userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task AddAsync(um_user_app entity) => Task.CompletedTask;
        public Task UpdateAsync(um_user_app entity) => Task.CompletedTask;
    }

    private sealed class FakeUserFlagRepository : IUmUserAppFlagRepository
    {
        public FakeUserFlagRepository(um_user_app_flag? flag) => Flag = flag;
        public um_user_app_flag? Flag { get; }
        public Task<um_user_app_flag?> GetByUserIdAsync(string userId) => Task.FromResult(Flag?.user_id == userId ? Flag : null);
        public Task AddAsync(um_user_app_flag entity) => Task.CompletedTask;
        public Task UpdateAsync(um_user_app_flag entity) => Task.CompletedTask;
        public Task AcquireLoginLockAsync(string userId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeSessionRepository : IUmUserAppSessionRepository
    {
        public FakeSessionRepository(um_user_app_session? session) => Session = session;
        public um_user_app_session? Session { get; }
        public string? RemovedUserId { get; private set; }
        public string? LastUpsertUserId { get; private set; }
        public Task<um_user_app_session?> GetByUserIdAsync(string userId) => Task.FromResult(Session?.user_id == userId ? Session : null);
        public Task UpsertAsync(string userId, string? sessionId) { LastUpsertUserId = userId; return Task.CompletedTask; }
        public Task RemoveAsync(string userId) { RemovedUserId = userId; return Task.CompletedTask; }
    }

    private sealed class FakeUserGroupRepository : IUmUserGroupRepository
    {
        private readonly um_user_group? _group;
        public FakeUserGroupRepository(um_user_group? group) => _group = group;
        public Task<um_user_group?> GetByIdAsync(string userId) => Task.FromResult(_group?.user_id == userId ? _group : null);
        public Task<um_user_group?> GetActiveByIdAsync(string userId, CancellationToken cancellationToken = default) => Task.FromResult<um_user_group?>(null);
        public Task<bool> ExistsActiveByUserAsync(string userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> ExistsActiveByGroupAsync(string groupId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<List<string>> GetActiveAdministratorUserIdsAsync(CancellationToken cancellationToken = default) => Task.FromResult(new List<string>());
        public Task<string?> GetGroupNameAsync(string groupId) => Task.FromResult<string?>(groupId);
        public Task AddAsync(um_user_group entity, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateAsync(um_user_group entity) => Task.CompletedTask;
    }

    private sealed class FakeJwtService : IJWTService
    {
        public string GenerateAccessToken(um_user_app user, IEnumerable<string> roles, string sessionId) => "access-token";
        public string GenerateRefreshToken() => "new-refresh-token";
        public ClaimsPrincipal? ValidateToken(string token) => null;
        public string? GetUserIdFromToken(string token) => null;
    }

    private sealed class FakePasswordHasher : IPasswordHasherService
    {
        public string HashPassword(string password) => password;
        public bool ValidatePassword(string enteredPassword, string storedHash) => true;
    }

    private sealed class FakeCurrentUserService : ICurrentUserService
    {
        public string? UserId => "user-1";
        public string? UserName => "user-1";
        public string? Email => null;
        public string? IpAddress => "127.0.0.1";
        public bool IsAuthenticated => true;
    }

    private sealed class FakeSessionNotifier : IUserSessionNotifier
    {
        public Task NotifySessionRevokedAsync(string userId, string? sessionId) => Task.CompletedTask;
        public Task NotifySessionIdleExpiredAsync(string userId, string? sessionId) => Task.CompletedTask;
    }

    private sealed class FakeSecurityPolicyProvider : ISecurityPolicyProvider
    {
        public Task<SecurityPolicySettings> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new SecurityPolicySettings());
    }

    private sealed class FakePasswordHistoryService : IPasswordHistoryService
    {
        public Task<bool> IsPasswordReusedAsync(string userId, string? currentHash, string candidatePassword, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
        public Task RecordPasswordAsync(string userId, string? previousHash, string? createdBy, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeUserPasswordHistoryRepository : IUmUserPasswordHistoryRepository
    {
        public Task<List<um_user_password_history>> GetRecentByUserAsync(string userId, int take, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<um_user_password_history>());
        public Task AddAsync(um_user_password_history entity, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
`.split('__PROJECT__').join(spec.projectName),
    'utf8'
  );

  await fs.writeFile(
    path.join(testsDir, 'SecretProtectorTests.cs'),
    `using System.Security.Cryptography;
using System.Text;

using __PROJECT__.Infrastructure.Services;

namespace __PROJECT__.Tests;

public class SecretProtectorTests
{
    private const string Passphrase = "test-passphrase-32-characters-long";

    [Fact]
    public void Protect_ProducesV2_AndRoundTrips()
    {
        var protectedValue = SecretProtector.Protect("secret-value", Passphrase);

        Assert.StartsWith("enc:v2:", protectedValue);
        Assert.Equal("secret-value", SecretProtector.Unprotect(protectedValue, Passphrase));
    }

    [Fact]
    public void Unprotect_LegacyV1_Works()
    {
        var legacy = EncryptLegacyV1("legacy-secret");

        Assert.Equal("legacy-secret", SecretProtector.Unprotect(legacy, Passphrase));
    }

    [Fact]
    public void Reencrypt_LegacyV1_ProducesV2()
    {
        var legacy = EncryptLegacyV1("legacy-secret");

        var upgraded = SecretProtector.Reencrypt(legacy, Passphrase);

        Assert.StartsWith("enc:v2:", upgraded);
        Assert.Equal("legacy-secret", SecretProtector.Unprotect(upgraded, Passphrase));
    }

    [Fact]
    public void Unprotect_TamperedV2_ReturnsNull()
    {
        var protectedValue = SecretProtector.Protect("tamper-value", Passphrase);
        var payload = Convert.FromBase64String(protectedValue["enc:v2:".Length..]);
        payload[^1] ^= 0xFF;
        var tampered = "enc:v2:" + Convert.ToBase64String(payload);

        Assert.Null(SecretProtector.Unprotect(tampered, Passphrase));
    }

    [Fact]
    public void Unprotect_WrongPassphrase_ReturnsNull()
    {
        var protectedValue = SecretProtector.Protect("secret-value", Passphrase);

        Assert.Null(SecretProtector.Unprotect(protectedValue, "wrong-passphrase-32-characters"));
    }

    [Fact]
    public void Protect_EmptyPassphrase_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => SecretProtector.Protect("secret-value", " "));
    }

    private static string EncryptLegacyV1(string value)
    {
        using var aes = Aes.Create();
        aes.Key = SHA256.HashData(Encoding.UTF8.GetBytes(Passphrase));
        aes.GenerateIV();
        using var encryptor = aes.CreateEncryptor();
        var plain = Encoding.UTF8.GetBytes(value);
        var cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
        var payload = new byte[aes.IV.Length + cipher.Length];
        Buffer.BlockCopy(aes.IV, 0, payload, 0, aes.IV.Length);
        Buffer.BlockCopy(cipher, 0, payload, aes.IV.Length, cipher.Length);
        return "enc:v1:" + Convert.ToBase64String(payload);
    }
}
`.split('__PROJECT__').join(spec.projectName),
    'utf8'
  );

  const solutionFile = path.join(outputDir, `${spec.projectName}.sln`);
  await runDotnet(
    ['sln', solutionFile, 'add', path.join(testsName, `${testsName}.csproj`)],
    outputDir,
    { DOTNET_CLI_TELEMETRY_OPTOUT: '1', DOTNET_NOLOGO: '1' }
  );
  console.log(pc.gray(`  tests        -> ${testsName}`));
}

async function addDockerFiles(spec, outputDir) {
  const dockerDir = path.join(outputDir, 'docker');
  await fs.ensureDir(dockerDir);
  const project = spec.projectName;
  const password = spec.dbPassword.replace(/'/g, "''");
  const defaultConnection = `Server=sql,1433;Database=${spec.dbName};User Id=${spec.dbUser};Password=${spec.dbPassword};TrustServerCertificate=True;Encrypt=False`;
  const auditConnection = `Server=sql,1433;Database=${spec.auditDbName};User Id=${spec.dbUser};Password=${spec.dbPassword};TrustServerCertificate=True;Encrypt=False`;

  await fs.writeFile(
    path.join(outputDir, 'Dockerfile.api'),
    `FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore "${project}.Api/${project}.Api.csproj"
RUN dotnet publish "${project}.Api/${project}.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "${project}.Api.dll"]
`,
    'utf8'
  );

  await fs.writeFile(
    path.join(outputDir, 'Dockerfile.web'),
    `FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish "${project}.Web/${project}.Web.csproj" -c Release -o /app/publish
RUN sed -i 's#https://localhost:7143#http://localhost:7143#g' /app/publish/wwwroot/appsettings.json

FROM nginx:alpine
COPY --from=build /app/publish/wwwroot /usr/share/nginx/html
COPY docker/nginx.conf /etc/nginx/conf.d/default.conf
EXPOSE 80
`,
    'utf8'
  );

  await fs.writeFile(
    path.join(dockerDir, 'nginx.conf'),
    `server {
    listen 80;
    server_name _;
    root /usr/share/nginx/html;
    index index.html;

    location / {
        try_files $uri $uri/ /index.html;
    }
}
`,
    'utf8'
  );

  await fs.writeFile(
    path.join(outputDir, '.dockerignore'),
    `**/bin
**/obj
**/node_modules
.git
.vs
`,
    'utf8'
  );

  await fs.writeFile(
    path.join(outputDir, 'docker-compose.yml'),
    `services:
  sql:
    image: mcr.microsoft.com/mssql/server:2022-latest
    environment:
      ACCEPT_EULA: "Y"
      MSSQL_SA_PASSWORD: '${password}'
    ports:
      - "1433:1433"
    healthcheck:
      test: ["CMD-SHELL", "/opt/mssql-tools18/bin/sqlcmd -S localhost -U ${spec.dbUser} -P '${password}' -C -Q 'SELECT 1' || exit 1"]
      interval: 10s
      timeout: 5s
      retries: 20

  api:
    build:
      context: .
      dockerfile: Dockerfile.api
    environment:
      ASPNETCORE_ENVIRONMENT: Development
      ConnectionStrings__DefaultConnection: '${defaultConnection}'
      ConnectionStrings__AuditLogConnection: '${auditConnection}'
      Seed__Enabled: "true"
      Cors__AllowedOrigins__0: "http://localhost:44353"
    ports:
      - "7143:8080"
    depends_on:
      sql:
        condition: service_healthy

  web:
    build:
      context: .
      dockerfile: Dockerfile.web
    ports:
      - "44353:80"
    depends_on:
      - api
`,
    'utf8'
  );

  console.log(pc.gray('  docker       -> Dockerfile.api, Dockerfile.web, docker-compose.yml'));
}

async function generate(spec, args) {
  const outputDir = path.resolve(process.cwd(), args.outputDir || spec.projectName);
  const cwd = path.resolve(process.cwd());

  if (!(await fs.pathExists(TEMPLATE_DIR))) {
    throw new Error(`Template directory not found: ${TEMPLATE_DIR}`);
  }

  if (outputDir === cwd || cwd.startsWith(outputDir + path.sep)) {
    throw new Error(`Refusing to use a parent/current directory as output: ${outputDir}`);
  }
  if (outputDir === TEMPLATE_DIR || outputDir.startsWith(TEMPLATE_DIR + path.sep)) {
    throw new Error(`Refusing to write inside the template directory: ${outputDir}`);
  }

  const outputExists = await fs.pathExists(outputDir);
  const outputEntries = outputExists ? await fs.readdir(outputDir) : [];
  const hasExistingContent = outputExists && outputEntries.length > 0;
  if (hasExistingContent && !args.force) {
    throw new Error(`Output directory is not empty: ${outputDir}. Use --force to continue.`);
  }

  let preservedSecrets = null;
  if (hasExistingContent && args.preserveSecrets) {
    preservedSecrets = await readExistingSecrets(outputDir, spec.projectName);
    if (preservedSecrets) {
      console.log(pc.gray('  secrets      -> preserved from existing output'));
    }
  }

  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const stagingDir = `${outputDir}.staging-${stamp}`;
  const backupDir = `${outputDir}.backup-${stamp}`;
  await fs.remove(stagingDir);
  await fs.ensureDir(stagingDir);

  try {
    console.log(pc.bold('\nGenerating solution...'));
    const excluded = new Set(['bin', 'obj', 'node_modules', '.vs']);
    await fs.copy(TEMPLATE_DIR, stagingDir, {
      overwrite: true,
      errorOnExist: false,
      filter: (src) => {
        const relative = path.relative(TEMPLATE_DIR, src);
        if (!relative) return true;
        return !relative.split(path.sep).some((part) => excluded.has(part));
      },
    });
    console.log(pc.gray('  template     -> copied'));

    await replaceTokensInTree(stagingDir, buildTokens(spec));
    await writeDevelopmentSettings(spec, stagingDir, preservedSecrets);
    console.log(pc.gray('  tokens       -> replaced'));

    if (!spec.includeMaui) {
      await removeMauiProject(spec, stagingDir);
    }

    await copyLogo(spec, stagingDir);

    if (spec.includeTests) {
      await addTestProject(spec, stagingDir);
    }

    if (spec.includeDocker) {
      await addDockerFiles(spec, stagingDir);
    }

    if (!args.skipBuild) {
      console.log(pc.bold('\nBuilding solution...'));
      await buildSolution(spec, stagingDir);
      console.log(pc.gray('  build        -> ok'));
    }

    if (spec.includeTests) {
      console.log(pc.bold('\nRunning tests...'));
      const testArgs = ['test', `${spec.projectName}.sln`, '-v:minimal'];
      if (!args.skipBuild) {
        testArgs.push('--no-build');
      }
      await runDotnet(testArgs, stagingDir, {
        DOTNET_CLI_TELEMETRY_OPTOUT: '1',
        DOTNET_NOLOGO: '1',
      });
      console.log(pc.gray('  tests        -> ok'));
    }

    if (!args.skipSeed) {
      console.log(pc.bold('\nPreparing databases...'));
      const { mainCreated, auditCreated } = await ensureDatabases(spec);
      console.log(pc.gray(`  main db      -> ${mainCreated ? 'created' : 'exists'}`));
      console.log(pc.gray(`  audit db     -> ${auditCreated ? 'created' : 'exists'}`));

      console.log(pc.bold('\nApplying migrations and seed...'));
      await seedDatabase(spec, stagingDir, { noBuild: !args.skipBuild });
      console.log(pc.gray('  seed         -> ok'));

      const procCount = await deployProcedures(spec, stagingDir);
      console.log(pc.gray(`  procedures   -> ${procCount} deployed`));
    } else {
      console.log(pc.yellow('  database     -> seed skipped (--skip-seed)'));
    }

    if (hasExistingContent) {
      await fs.move(outputDir, backupDir, { overwrite: false });
      try {
        await fs.move(stagingDir, outputDir, { overwrite: false });
      } catch (swapError) {
        if ((await fs.pathExists(backupDir)) && !(await fs.pathExists(outputDir))) {
          await fs.move(backupDir, outputDir, { overwrite: false });
        }
        throw swapError;
      }
      console.log(pc.yellow(`  output       -> replaced (backup: ${path.basename(backupDir)})`));
    } else {
      if (outputExists) {
        await fs.remove(outputDir);
      }
      await fs.move(stagingDir, outputDir, { overwrite: false });
    }
  } catch (error) {
    await fs.remove(stagingDir).catch(() => {});
    throw error;
  }

  const solutionFile = path.join(outputDir, `${spec.projectName}.sln`);
  if (!(await fs.pathExists(solutionFile))) {
    console.log(pc.yellow('\nTemplate skeleton copied, but the .NET solution is not ready yet.'));
  }

  console.log(pc.bold('\nNext steps'));
  console.log(`  cd ${path.relative(process.cwd(), outputDir)}`);
  console.log(`  dotnet run --project ${spec.projectName}.Api`);
  console.log(`  dotnet run --project ${spec.projectName}.Web`);
  if (spec.includeMaui) {
    console.log(`  dotnet build ${spec.projectName}.App -f net10.0-windows10.0.19041.0`);
  }
}
module.exports = { generate, buildTokens, replaceContent, replaceTokensInTree };

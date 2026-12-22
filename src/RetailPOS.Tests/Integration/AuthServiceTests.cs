using RetailPOS.Application.Services;
using RetailPOS.Core.Exceptions;
using RetailPOS.Infrastructure.Database;
using RetailPOS.Infrastructure.Repositories;
using RetailPOS.Infrastructure.Security;

namespace RetailPOS.Tests.Integration;

public sealed class AuthServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private DateTime _now = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

    public AuthServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"xonit_auth_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "retailpos.db"));
    }

    private async Task<AuthService> CreateServiceAsync()
    {
        await new DatabaseMigrationRunner(_factory).MigrateAsync();
        var repo = new UserRepository(_factory);
        // Use minimum allowed iterations in unit tests for speed
        var hasher = new Pbkdf2PasswordHasher(10_000);
        return new AuthService(repo, hasher, utcNow: () => _now);
    }

    [Fact]
    public async Task SetupLoginChangeAndRecoverPassword_WorkEndToEnd()
    {
        var auth = await CreateServiceAsync();
        Assert.True(await auth.RequiresInitialSetupAsync());

        var setup = await auth.CreateInitialAdminAsync("admin", "Store Admin", "Secret123!");
        Assert.False(await auth.RequiresInitialSetupAsync());
        Assert.False(string.IsNullOrWhiteSpace(setup.RecoveryCode));

        var user = await auth.LoginAsync("admin", "Secret123!");
        Assert.Equal("admin", user.Username);

        await auth.ChangePasswordAsync(user.UserId, "Secret123!", "NewPass456!");
        await Assert.ThrowsAsync<AuthenticationException>(() => auth.LoginAsync("admin", "Secret123!"));

        var loggedIn = await auth.LoginAsync("admin", "NewPass456!");
        Assert.Equal(user.UserId, loggedIn.UserId);

        await auth.ResetPasswordWithRecoveryCodeAsync("admin", setup.RecoveryCode.ToLowerInvariant(), "Recovered789!");
        var afterRecovery = await auth.LoginAsync("admin", "Recovered789!");
        Assert.Equal(user.UserId, afterRecovery.UserId);
    }

    [Fact]
    public async Task LoginAsync_LocksAccountAfterMaxFailedAttempts()
    {
        var auth = await CreateServiceAsync();
        await auth.CreateInitialAdminAsync("admin", "Store Admin", "Correct123!");

        for (var i = 0; i < AuthService.MaxFailedAttempts; i++)
        {
            await Assert.ThrowsAsync<AuthenticationException>(() => auth.LoginAsync("admin", "WrongPass"));
        }

        // Even correct password is blocked during lockout
        await Assert.ThrowsAsync<AuthenticationException>(() => auth.LoginAsync("admin", "Correct123!"));

        // Advance time past lockout duration
        _now = _now.Add(AuthService.LockoutDuration).AddSeconds(1);
        var user = await auth.LoginAsync("admin", "Correct123!");
        Assert.Equal(0, user.FailedLoginAttempts);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, true);
        }
        catch { }
    }
}

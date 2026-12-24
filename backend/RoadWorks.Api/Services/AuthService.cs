using System.Collections.Generic;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using RoadWorks.Api.Contracts;

namespace RoadWorks.Api.Services;

public sealed record AuthOptions(string? BootstrapSecret, TimeSpan SessionLifetime);

public interface IAppAuthService
{
    Task<AuthStatusResponse> Status(HttpContext context, CancellationToken ct);
    Task<AuthSessionResponse> Login(LoginRequest request, HttpContext context, CancellationToken ct);
    Task<UserResponse> Bootstrap(BootstrapAdminRequest request, CancellationToken ct);
    Task<AuthUser?> Authenticate(HttpContext context, CancellationToken ct);
    Task Logout(HttpContext context, CancellationToken ct);
}

public static class RequestIdentity
{
    public const string UserItem = "RoadWorks.AuthUser";
    public const string ExpiredItem = "RoadWorks.SessionExpired";
    public const string ExpiresItem = "RoadWorks.SessionExpires";

    public static AuthUser? Get(HttpContext? context) => context?.Items[UserItem] as AuthUser;
}

public static class PasswordSecurity
{
    private const int Iterations = 300_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private static readonly string DummyHash = Hash("roadworks-invalid-login-dummy");

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"PBKDF2-SHA256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string? password, string? encoded)
    {
        if (password is null || string.IsNullOrWhiteSpace(encoded)) return false;
        var parts = encoded.Split('$');
        if (parts.Length != 4 || parts[0] != "PBKDF2-SHA256" || !int.TryParse(parts[1], out var iterations) || iterations < 100_000) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static bool VerifyOrDummy(string? password, string? encoded)
        => Verify(password, encoded ?? DummyHash) || (encoded is null && Verify(password, DummyHash));
}

public sealed class AuthService(NpgsqlDataSource source, AuthOptions options, ISecurityAuditService audit) : IAppAuthService
{
    public const string CookieName = "roadworks_session";
    private const string LoginDisabledHash = "!LOGIN_DISABLED";

    public async Task<AuthStatusResponse> Status(HttpContext context, CancellationToken ct)
    {
        var user = await Authenticate(context, ct);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM users WHERE active AND password_hash <> $1)", connection);
        command.Parameters.Add(new NpgsqlParameter { Value = LoginDisabledHash });
        var hasActiveUsers = Convert.ToBoolean(await command.ExecuteScalarAsync(ct));
        DateTimeOffset? expiresAt = context.Items[RequestIdentity.ExpiresItem] is DateTimeOffset value ? value : null;
        return new(!hasActiveUsers, !string.IsNullOrWhiteSpace(options.BootstrapSecret), user is not null, user, expiresAt);
    }

    public async Task<AuthSessionResponse> Login(LoginRequest request, HttpContext context, CancellationToken ct)
    {
        var identifier = RequiredText(request.Identifier, "Username or email", 254);
        Require(request.Password is not null && request.Password.Length <= 200, "Password is required.");
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT user_id,username,email,password_hash,role,active
            FROM users
            WHERE LOWER(username)=LOWER($1) OR LOWER(email)=LOWER($1)
            ORDER BY user_id
            LIMIT 1
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = identifier });
        await using var reader = await command.ExecuteReaderAsync(ct);
        long id = 0;
        string? username = null, email = null, passwordHash = null, role = null;
        var active = false;
        if (await reader.ReadAsync(ct))
        {
            id = reader.GetInt64(0);
            username = reader.GetString(1);
            email = reader.IsDBNull(2) ? null : reader.GetString(2);
            passwordHash = reader.GetString(3);
            role = reader.GetString(4);
            active = reader.GetBoolean(5);
        }
        await reader.DisposeAsync();

        if (id == 0 || !active || passwordHash == LoginDisabledHash || !PasswordSecurity.VerifyOrDummy(request.Password, passwordHash))
        {
            await transaction.CommitAsync(ct);
            await audit.Write(null, "LOGIN_FAILURE", null, ct);
            throw new UnauthorizedAccessException("Invalid username/email or password.");
        }

        var user = new AuthUser(id, username!, email, AppRoles.Normalize(role!));
        var token = CreateToken();
        var tokenHash = HashToken(token);
        var expiresAt = DateTimeOffset.UtcNow.Add(options.SessionLifetime);
        await using var session = new NpgsqlCommand("""
            INSERT INTO user_sessions(session_id,user_id,token_hash,expires_at)
            VALUES($1,$2,$3,$4)
            """, connection, transaction);
        session.Parameters.Add(new NpgsqlParameter { Value = Guid.NewGuid() });
        session.Parameters.Add(new NpgsqlParameter { Value = id });
        session.Parameters.Add(new NpgsqlParameter { Value = tokenHash });
        session.Parameters.Add(new NpgsqlParameter { Value = expiresAt });
        await session.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        await audit.Write(id, "LOGIN_SUCCESS", id, ct);
        SetCookie(context, token, expiresAt);
        return new(user, expiresAt);
    }

    public async Task<UserResponse> Bootstrap(BootstrapAdminRequest request, CancellationToken ct)
    {
        Require(!string.IsNullOrWhiteSpace(options.BootstrapSecret), "First-admin bootstrap is not configured on the server.");
        Require(SecretMatches(options.BootstrapSecret!, request.BootstrapSecret), "The bootstrap secret is invalid.");
        var username = NormalizeUsername(request.Username);
        var email = NormalizeEmail(request.Email);
        var password = ValidatePassword(request.Password);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var lockCommand = new NpgsqlCommand("SELECT pg_advisory_xact_lock(864210)", connection, transaction))
            await lockCommand.ExecuteNonQueryAsync(ct);
        await using (var existing = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM users WHERE active AND password_hash <> $1)", connection, transaction))
        {
            existing.Parameters.Add(new NpgsqlParameter { Value = LoginDisabledHash });
            if (Convert.ToBoolean(await existing.ExecuteScalarAsync(ct)))
                throw new InvalidOperationException("First-admin setup is already complete.");
        }
        await using var command = new NpgsqlCommand("""
            INSERT INTO users(username,email,password_hash,role,active)
            VALUES($1,$2,$3,'ADMIN',TRUE)
            RETURNING user_id,username,email,role,active,created_at
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = username });
        command.Parameters.Add(new NpgsqlParameter { Value = email ?? (object)DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { Value = PasswordSecurity.Hash(password) });
        await using var reader = await command.ExecuteReaderAsync(ct);
        Require(await reader.ReadAsync(ct), "The first Admin could not be created.");
        var response = ReadUser(reader);
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        await audit.Write(null, "FIRST_ADMIN_CREATED", response.Id, ct);
        return response;
    }

    public async Task<AuthUser?> Authenticate(HttpContext context, CancellationToken ct)
    {
        if (context.Items.TryGetValue(RequestIdentity.UserItem, out var known) && known is AuthUser existing) return existing;
        var token = context.Request.Cookies[CookieName];
        if (string.IsNullOrWhiteSpace(token)) return null;
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT s.user_id,u.username,u.email,u.role,u.active,u.password_hash,s.expires_at,s.revoked_at
            FROM user_sessions s JOIN users u USING(user_id)
            WHERE s.token_hash=$1
            """, connection);
        command.Parameters.Add(new NpgsqlParameter { Value = HashToken(token) });
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var userId = reader.GetInt64(0);
        var username = reader.GetString(1);
        var email = reader.IsDBNull(2) ? null : reader.GetString(2);
        var role = reader.GetString(3);
        var active = reader.GetBoolean(4);
        var passwordHash = reader.GetString(5);
        var expiresAt = reader.GetFieldValue<DateTimeOffset>(6);
        var revoked = !reader.IsDBNull(7);
        await reader.DisposeAsync();
        if (revoked || !active || passwordHash == LoginDisabledHash)
        {
            context.Response.Cookies.Delete(CookieName);
            return null;
        }
        if (expiresAt <= DateTimeOffset.UtcNow)
        {
            await using var revoke = new NpgsqlCommand("UPDATE user_sessions SET revoked_at=NOW() WHERE token_hash=$1 AND revoked_at IS NULL", connection);
            revoke.Parameters.Add(new NpgsqlParameter { Value = HashToken(token) });
            await revoke.ExecuteNonQueryAsync(ct);
            context.Items[RequestIdentity.ExpiredItem] = true;
            context.Response.Cookies.Delete(CookieName);
            await audit.Write(userId, "SESSION_EXPIRED", userId, ct);
            return null;
        }
        var user = new AuthUser(userId, username, email, AppRoles.Normalize(role));
        context.Items[RequestIdentity.UserItem] = user;
        context.Items[RequestIdentity.ExpiresItem] = expiresAt;
        var identity = new ClaimsIdentity("RoadWorksSession", ClaimTypes.Name, ClaimTypes.Role);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Name, user.Username));
        if (user.Email is not null) identity.AddClaim(new Claim(ClaimTypes.Email, user.Email));
        identity.AddClaim(new Claim(ClaimTypes.Role, user.Role));
        context.User = new ClaimsPrincipal(identity);
        return user;
    }

    public async Task Logout(HttpContext context, CancellationToken ct)
    {
        var user = await Authenticate(context, ct);
        var token = context.Request.Cookies[CookieName];
        if (!string.IsNullOrWhiteSpace(token))
        {
            await using var connection = await source.OpenConnectionAsync(ct);
            await using var command = new NpgsqlCommand("UPDATE user_sessions SET revoked_at=COALESCE(revoked_at,NOW()) WHERE token_hash=$1", connection);
            command.Parameters.Add(new NpgsqlParameter { Value = HashToken(token) });
            await command.ExecuteNonQueryAsync(ct);
        }
        if (user is not null) await audit.Write(user.Id, "LOGOUT", user.Id, ct);
        context.Response.Cookies.Delete(CookieName);
        context.Items.Remove(RequestIdentity.UserItem);
    }

    private void SetCookie(HttpContext context, string token, DateTimeOffset expiresAt)
        => context.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Expires = expiresAt,
            IsEssential = true,
            Path = "/"
        });

    private static string CreateToken()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static byte[] HashToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static bool SecretMatches(string expected, string? actual)
    {
        if (actual is null) return false;
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var actualHash = SHA256.HashData(Encoding.UTF8.GetBytes(actual));
        return CryptographicOperations.FixedTimeEquals(expectedHash, actualHash);
    }

    internal static UserResponse ReadUser(NpgsqlDataReader reader)
        => new(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), AppRoles.Normalize(reader.GetString(3)), reader.GetBoolean(4), reader.GetFieldValue<DateTimeOffset>(5));

    internal static string NormalizeUsername(string? value)
    {
        var result = RequiredText(value, "Username", 100).ToLowerInvariant();
        Require(result.Length >= 3 && !result.Any(char.IsWhiteSpace), "Username must contain at least three non-space characters.");
        return result;
    }

    internal static string? NormalizeEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var result = value.Trim().ToLowerInvariant();
        Require(result.Length <= 254 && result.Contains('@') && !result.Any(char.IsWhiteSpace), "Email address is invalid.");
        return result;
    }

    internal static string ValidatePassword(string? value)
    {
        Require(!string.IsNullOrEmpty(value) && value.Length is >= 8 and <= 200, "Password must be between 8 and 200 characters.");
        return value!;
    }

    internal static string RequiredText(string? value, string field, int max)
    {
        Require(!string.IsNullOrWhiteSpace(value) && value.Trim().Length <= max, $"{field} is required (maximum {max} characters).");
        return value!.Trim();
    }

    internal static void Require(bool valid, string message)
    {
        if (!valid) throw new ArgumentException(message);
    }
}
